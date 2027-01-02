using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Options;
using TNServicesApp_API.Common.Configuration;
using TNServicesApp_API.Common.Data;
using TNServicesApp_API.Common.Realtime;   // [25-12-2026] change 034: a confirmed invitation updates open pages
using TNServicesApp_API.Common.Security;

namespace TNServicesApp_API.Common.Mail;

/// <summary>
/// [17-12-2026] New: replaces EmailDispatcherWorker. Sends the mails waiting in each domain database's dbo.MailOutbox
/// (procedure TNS_SP_MailOutbox: claim -> send -> sent / retry / failed). Idle = one cheap look every 30 seconds per domain, and
/// at once when this API queues a mail (<see cref="MailOutbox.Wake"/>). Claims are taken with READPAST, so two API
/// servers never send the same mail. A mail that was claimed but not reported (crash) is taken again after 5 minutes and
/// Brevo's idempotency key stops a second delivery.
/// Keeps the daily limit (Email:DailyLimit, Brevo free = 300) over all domains together. While Brevo isn't configured
/// nothing is taken: mails simply wait in the outbox.
/// </summary>
public sealed class MailOutboxWorker(
    MailOutbox outbox,
    IDataAccess db,
    IDomainRegistry domains,
    DataCrypto crypto,
    IServiceScopeFactory scopes,
    IOptions<EmailOptions> options,
    IOptions<BrevoOptions> brevo,
    MailMonitor monitor,
    IRealtimeNotifier realtime,   // [25-12-2026] change 034
    ILogger<MailOutboxWorker> logger) : BackgroundService
{
    private const int Batch = 10;
    private static readonly TimeSpan Idle = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan AfterFault = TimeSpan.FromSeconds(15);

    private readonly EmailOptions _o = options.Value;
    private readonly Dictionary<string, int> _sentToday = new(StringComparer.Ordinal);   // per domain, from the database
    private DateTime _day;
    private bool _pauseLogged;

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        if (!brevo.Value.IsConfigured)
        {
            logger.LogWarning("Mail is OFF: Brevo:ApiKey is not configured. Mails wait in the outbox until it is.");
            return;
        }
        monitor.CheckAfter(TimeSpan.Zero);   // start-up check: "Mail CONNECTED" / "Mail NOT CONNECTED" in the log

        while (!stop.IsCancellationRequested)
        {
            var more = false;
            try
            {
                if (DateTime.UtcNow.Date != _day)   // a new day (UTC): counts are read again from each database
                {
                    (_day, _pauseLogged) = (DateTime.UtcNow.Date, false);
                    _sentToday.Clear();
                }
                foreach (var domain in domains.EnabledCodes) more |= await RunAsync(domain, stop);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                if (ex is DataAccessException) logger.LogWarning("Mail outbox can't be read now (database); next try in {Seconds} s", AfterFault.TotalSeconds);
                else logger.LogError(ex, "Mail outbox round failed; next try in {Seconds} s", AfterFault.TotalSeconds);
                await outbox.WaitAsync(AfterFault, stop);
                continue;
            }
            if (!more) await outbox.WaitAsync(Idle, stop);
        }
    }

    /// <returns>true when a full batch was taken, so more may be waiting.</returns>
    private async Task<bool> RunAsync(string domain, CancellationToken ct)
    {
        if (!_sentToday.ContainsKey(domain))
        {
            var status = await db.ExecuteAsync<OutboxStatus>(domain, MailOutbox.Procedure, "status", null, ct);
            _sentToday[domain] = status.Data?.SentToday ?? 0;
        }

        var remaining = _o.DailyLimit - _sentToday.Values.Sum();
        if (remaining <= 0)
        {
            if (!_pauseLogged) logger.LogWarning("Mail PAUSED: the daily limit of {Limit} is used; sending goes on tomorrow (UTC)", _o.DailyLimit);
            _pauseLogged = true;
            return false;
        }

        var take = Math.Min(Batch, remaining);
        var claim = await db.ExecuteAsync<Claim>(domain, MailOutbox.Procedure, "claim", new { take }, ct);
        if (!claim.IsSuccess || claim.Data is null)
        {
            logger.LogWarning("Mail outbox claim refused in {Domain} ({Code})", domain, claim.Code);
            return false;
        }

        _sentToday[domain] = claim.Data.SentToday;
        foreach (var mail in claim.Data.Mails) await SendOneAsync(domain, mail, ct);
        return claim.Data.Mails.Length == take;
    }

    private async Task SendOneAsync(string domain, ClaimedMail mail, CancellationToken ct)
    {
        var plain = mail.Body is null ? null : crypto.Decrypt(mail.Body);
        if (plain is null)
        {
            logger.LogError("Mail {MailId} ({Template}) can't be read with this server's Crypto:DataKey; marked failed", mail.MailId, mail.TemplateKey);
            await ReportAsync(domain, "failed", new { mailId = mail.MailId, error = "Can't be read with this server's key." }, ct);
            return;
        }

        MailBody? body;
        try { body = JsonSerializer.Deserialize<MailBody>(plain, SqlDataAccess.Json); }
        finally { CryptographicOperations.ZeroMemory(plain); }   // a sign-in code stays in memory no longer than needed
        if (body is null) return;

        // [25-12-2026] change 034: a mail with a file (the final invitation's PDF): its bytes are fetched now (claims stay small)
        // and decrypted only here; one that can't be read is dropped like an unreadable body
        MailAttachment? file = null;
        if (mail.HasAttachment)
        {
            var stored = await db.ExecuteAsync<AttachmentAnswer>(domain, MailOutbox.Procedure, "attachment", new { mailId = mail.MailId }, ct);
            var bytes = stored.Data?.Attachment is { } enc ? crypto.Decrypt(enc) : null;
            if (bytes is null)
            {
                logger.LogError("Mail {MailId} ({Template}): its attachment can't be read; marked failed", mail.MailId, mail.TemplateKey);
                await ReportAsync(domain, "failed", new { mailId = mail.MailId, error = "The attachment can't be read with this server's key." }, ct);
                return;
            }
            file = new MailAttachment(mail.AttachmentName ?? "attachment.pdf", bytes);
        }

        var item = new OutboxItem(new EmailMessage(mail.ToEmail, mail.ToName, mail.Subject, body.Html, body.Text, mail.TemplateKey, file),
                                  mail.MailKey, mail.Tries);
        SendResult result;
        using (var scope = scopes.CreateScope())   // typed HttpClient per mail: handler rotation keeps DNS fresh
            result = await scope.ServiceProvider.GetRequiredService<IEmailSender>().SendAsync(item, ct);

        switch (result.Outcome)
        {
            case SendOutcome.Sent:
                _sentToday[domain]++;
                // "accepted" is not "delivered": MailMonitor asks Brevo a few seconds later whether it arrived
                logger.LogInformation("Mail ACCEPTED by Brevo: {Template} {MailId}, {Detail}", mail.TemplateKey, mail.MailId, result.Detail ?? "by an earlier try");
                monitor.Accepted(item, result.Detail);
                await ReportAsync(domain, "sent", new { mailId = mail.MailId, providerMessageId = result.Detail }, ct);
                break;

            case SendOutcome.LimitReached:   // Brevo says today's quota is used: pause everything until tomorrow
                _sentToday[domain] = _o.DailyLimit;
                await ReportAsync(domain, "retry", new { mailId = mail.MailId, error = Short(result.Detail), delaySeconds = 3600 }, ct);
                break;

            case SendOutcome.RetryLater:
                // base * 2^(try-1), at most 1 hour (the procedure's upper limit); the procedure gives up after MailMaxTries
                var delay = (int)Math.Min(3600, _o.RetryBaseDelaySeconds * Math.Pow(2, Math.Max(0, mail.Tries - 1)));
                var retry = await ReportAsync(domain, "retry", new { mailId = mail.MailId, error = Short(result.Detail), delaySeconds = delay }, ct);
                var gaveUp = retry?.GaveUp == true;
                if (gaveUp) logger.LogError("Mail {MailId} DROPPED after {Tries} tries: {Reason}", mail.MailId, mail.Tries, result.Detail);
                else logger.LogWarning("Mail {MailId} not sent ({Reason}); next try in {Seconds} s", mail.MailId, result.Detail, delay);
                monitor.Failed(item, result.Detail, dropped: gaveUp);
                break;

            default:   // e.g. a bad address: can never work
                logger.LogError("Mail {MailId} DROPPED: {Reason}", mail.MailId, result.Detail);
                monitor.Failed(item, result.Detail, dropped: true);
                await ReportAsync(domain, "failed", new { mailId = mail.MailId, error = Short(result.Detail) }, ct);
                break;
        }
    }

    /// <summary>A lost report is safe: the mail is taken again after its 5-minute claim and Brevo drops the repeat.
    /// [25-12-2026] Change 034: when the procedure answers "changed" (a final invitation was sent or dropped), the open pages
    /// of that school / area update at once (numbers only, no names).</summary>
    private async Task<RetryAnswer?> ReportAsync(string domain, string step, object input, CancellationToken ct)
    {
        try
        {
            var r = await db.ExecuteAsync<RetryAnswer>(domain, MailOutbox.Procedure, step, input, ct);
            if (!r.IsSuccess) logger.LogWarning("Mail outbox '{Step}' refused ({Code})", step, r.Code);
            if (r.Data?.Changed is { } c)
                _ = realtime.ChangedAsync(domain, new ChangedMessage(c.Kind, c.SchoolId, c.ConstituencyId, HomeConstituencyId: c.HomeConstituencyId));
            return r.Data;
        }
        catch (DataAccessException)
        {
            logger.LogWarning("Mail outbox '{Step}' not saved (database); the mail is checked again in 5 minutes", step);
            return null;
        }
    }

    private static string? Short(string? text) => text is { Length: > 300 } ? text[..300] : text;

    private sealed record OutboxStatus(int SentToday);
    private sealed record Claim(ClaimedMail[] Mails, int SentToday);
    private sealed record ClaimedMail(long MailId, Guid MailKey, string ToEmail, string? ToName, string Subject, string TemplateKey, byte[]? Body, int Tries,
                                      bool HasAttachment = false, string? AttachmentName = null);   // [25-12-2026] change 034
    private sealed record RetryAnswer(bool GaveUp, ChangedHint? Changed = null);   // [25-12-2026] + Changed (034; sent / retry / failed)
    private sealed record ChangedHint(string Kind, int? SchoolId, int? ConstituencyId, int? HomeConstituencyId);   // [25-12-2026] change 034
    private sealed record AttachmentAnswer(byte[]? Attachment);   // [25-12-2026] change 034
}
