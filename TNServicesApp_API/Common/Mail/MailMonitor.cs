using Microsoft.Extensions.Options;
using TNServicesApp_API.Common.Configuration;

namespace TNServicesApp_API.Common.Mail;

/// <param name="Result">"sending", "delivered" or "failed".</param>
public sealed record LastMail(string Template, string? MessageId, DateTime At, string Result, string? Reason = null);

/// <param name="State">"checking", "connected", "problem" or "off".</param>
/// <param name="TestInbox">Development only: the inbox that gets a copy of every mail ([17-12-2026] a copy; the person gets it too).</param>
public sealed record MailStatus(string State, string? Problem, string Sender, string? TestInbox, LastMail? Last);

/// <summary>
/// [16-12-2026] Is Brevo accepting our mail, and did the last one arrive? Shown in the app and in the API log
/// ("Mail CONNECTED / NOT CONNECTED / DELIVERED / NOT DELIVERED"). It only reads Brevo's own log, so a check never
/// uses up a mail. Checks run in the background, one at a time: at start-up, after each mail, and when somebody looks.
/// </summary>
public sealed class MailMonitor(IServiceScopeFactory scopes, IOptions<BrevoOptions> brevo, ILogger<MailMonitor> logger)
{
    private static readonly TimeSpan FreshFor = TimeSpan.FromSeconds(30);       // Brevo allows 5 of these checks a minute
    private static readonly TimeSpan DeliveryDelay = TimeSpan.FromSeconds(10);  // time for a mail to arrive before asking
    private static readonly TimeSpan DeliveryWait = TimeSpan.FromMinutes(2);    // after this, only ask when somebody looks

    private readonly BrevoOptions _o = brevo.Value;
    private Connection _connection = new(brevo.Value.IsConfigured ? "checking" : "off");
    private LastMail? _last;
    private DateTime _checkedAt;
    private int _checking;   // 1 = a check is planned or running
    private Task _check = Task.CompletedTask;   // [19-12-2026] that check, so a code request can wait for it

    /// <summary>Answers at once with what is known; refreshes in the background when that is old.</summary>
    public MailStatus Current()
    {
        if (DateTime.UtcNow - _checkedAt > FreshFor) CheckAfter(TimeSpan.Zero);
        var (state, problem) = _connection;
        return new(state, problem, _o.SenderEmail, _o.TestRecipient, _last);
    }

    /// <summary>Brevo took the mail: find out soon whether it arrived.</summary>
    public void Accepted(OutboxItem item, string? messageId)
    {
        _last = new(item.Message.TemplateKey, messageId, DateTime.UtcNow, "sending");
        CheckAfter(DeliveryDelay);
    }

    /// <summary>A try failed. When it was the last one, the mail is lost; in any case see whether the connection is broken.</summary>
    public void Failed(OutboxItem item, string? reason, bool dropped)
    {
        if (dropped) _last = new(item.Message.TemplateKey, null, DateTime.UtcNow, "failed", reason);
        CheckAfter(TimeSpan.Zero);
    }

    public void CheckAfter(TimeSpan delay)
    {
        if (!_o.IsConfigured || Interlocked.Exchange(ref _checking, 1) == 1) return;
        _check = Task.Run(async () =>   // [19-12-2026] kept (was discarded): CanSendAsync waits for it
        {
            try
            {
                await Task.Delay(delay);
                await CheckAsync();
            }
            catch (Exception ex) { logger.LogError(ex, "Mail status check failed"); }
            finally { Volatile.Write(ref _checking, 0); }

            // not arrived yet, or a newer mail was sent during this check → look again
            if (_last is { Result: "sending" } last && DateTime.UtcNow - last.At < DeliveryWait) CheckAfter(DeliveryDelay);
        });
    }

    /// <summary>
    /// [19-12-2026] Can a mail go out now? Not while Brevo isn't set up, or refused us / couldn't be reached at the last
    /// check. A problem older than 30 s is checked again first (waiting at most 3 s), so a fixed problem never blocks.
    /// Asked before a sign-in code is made: a code whose mail can't go out only locks the person out (owner, 18-12-2026).
    /// </summary>
    public async Task<bool> CanSendAsync()
    {
        if (!_o.IsConfigured) return false;
        if (_connection.State != "problem")
        {
            Current();   // fine, or not known yet: go on (and look again when the last check is old)
            return true;
        }
        if (DateTime.UtcNow - _checkedAt > FreshFor)
        {
            CheckAfter(TimeSpan.Zero);
            await Task.WhenAny(_check, Task.Delay(TimeSpan.FromSeconds(3)));
        }
        return _connection.State != "problem";
    }

    private async Task CheckAsync()
    {
        var last = _last;
        MailCheck check;
        using (var scope = scopes.CreateScope())
            check = await scope.ServiceProvider.GetRequiredService<IEmailSender>().CheckAsync(last?.MessageId, CancellationToken.None);
        _checkedAt = DateTime.UtcNow;
        if (check.HttpStatus == 429) return;   // asked too often: keep what we know

        SetConnection(check);
        if (check.Delivered is not { } delivered || last is not { Result: "sending" }) return;

        var result = last with { Result = delivered ? "delivered" : "failed", Reason = check.Reason };
        Interlocked.CompareExchange(ref _last, result, last);   // don't overwrite a newer mail
        if (delivered) logger.LogInformation("Mail DELIVERED: {Template} {MessageId}", last.Template, last.MessageId);
        else logger.LogWarning("Mail NOT DELIVERED: {Template} {MessageId}: {Reason}", last.Template, last.MessageId, check.Reason);
    }

    /// <summary>Logs only when something changed.</summary>
    private void SetConnection(MailCheck check)
    {
        var now = check.HttpStatus == 200 ? new Connection("connected") : new Connection("problem", Explain(check));
        if (now == _connection) return;
        _connection = now;

        if (check.HttpStatus == 200)
            logger.LogInformation("Mail CONNECTED: Brevo accepts our key and internet address. From {Sender}, to {To}",
                _o.SenderEmail, _o.TestRecipient is null ? "the real person" : "the real person + a copy to " + _o.TestRecipient + " (TEST MODE: every mail)");   // [17-12-2026] copy, not instead
        else
            logger.LogWarning("Mail NOT CONNECTED: {Problem} (HTTP {Status}: {Reason})", now.Problem, check.HttpStatus, check.Reason);
    }

    private sealed record Connection(string State, string? Problem = null);

    private static string Explain(MailCheck check) => check.HttpStatus switch
    {
        0 => "Brevo can't be reached from this server.",
        401 when check.Reason?.Contains("IP address", StringComparison.OrdinalIgnoreCase) == true =>
            "Brevo doesn't know this server's internet address. Allow it in Brevo: Settings > Security > Authorised IPs.",
        401 or 403 => "Brevo refused the API key.",
        _ => "Brevo has a problem right now."
    };
}
