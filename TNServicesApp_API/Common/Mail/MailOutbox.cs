using System.Text.Json;
using System.Text.Json.Serialization;   // [25-12-2026] change 034: the attachment fields are left out when empty
using System.Threading.Channels;
using TNServicesApp_API.Common.Data;
using TNServicesApp_API.Common.Security;

namespace TNServicesApp_API.Common.Mail;

/// <summary>[17-12-2026] What a template makes. No address: the database takes it from dbo.Users when the mail is queued.</summary>
public sealed record MailContent(string Subject, string HtmlBody, string TextBody, string TemplateKey);

/// <summary>One mail as the sender hands it to Brevo. [25-12-2026] change 034: + an attachment (the final invitation's PDF).</summary>
public sealed record EmailMessage(string ToEmail, string? ToName, string Subject, string HtmlBody, string TextBody, string TemplateKey,
                                  MailAttachment? Attachment = null);

/// <summary>[25-12-2026] Change 034: a file sent with a mail (decrypted only in the sender, just before Brevo gets it).</summary>
public sealed record MailAttachment(string Name, byte[] Content);

/// <summary>
/// One mail being sent. [17-12-2026] The Id is the outbox row's MailKey: the same on every try, even after a restart,
/// and sent as Brevo's idempotency key, so a retry after a lost answer can't deliver the mail twice.
/// </summary>
public sealed class OutboxItem(EmailMessage message, Guid id, int attempts)
{
    public Guid Id { get; } = id;
    public EmailMessage Message { get; } = message;
    public int Attempts { get; } = attempts;
}

/// <summary>[17-12-2026] The "mail" object every procedure takes: subject and template in plain text, the body encrypted.
/// [25-12-2026] Change 034: + an attachment, encrypted too (TNS_INT_SP_QueueMail keeps it in MailOutbox.Attachment and wipes it once sent).</summary>
public sealed record MailPacket(string Subject, string TemplateKey, string Body,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Attachment = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AttachmentName = null);

internal sealed record MailBody(string Html, string Text);

/// <summary>
/// [17-12-2026] New: replaces the in-memory queue (EmailQueue), which lost waiting mail when the API restarted.
/// Every mail now waits in the domain database's dbo.MailOutbox (procedures TNS_SP_Auth / TNS_SP_Users queue their own mails in
/// the same transaction as the change; others use <see cref="TryAddAsync"/>). The body (it can hold a sign-in code) is
/// encrypted here first, so the database never holds it readable, and it is wiped there once sent.
/// <see cref="MailOutboxWorker"/> sends them; <see cref="Wake"/> makes it look at once instead of at its next round.
/// </summary>
public sealed class MailOutbox(IDataAccess db, DataCrypto crypto, ILogger<MailOutbox> logger)
{
    // [02-01-2027] change 060: procedure names without numbers (was TNS_013_SP_MailOutbox)
    public const string Procedure = "dbo.TNS_SP_MailOutbox";

    // Capacity 1, extra signals dropped: any number of wake-ups while the sender is busy = one more round
    private readonly Channel<bool> _wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    {
        FullMode = BoundedChannelFullMode.DropWrite,
        SingleReader = true
    });

    public MailPacket Pack(MailContent mail) => new(mail.Subject, mail.TemplateKey,
        Convert.ToBase64String(crypto.Encrypt(JsonSerializer.SerializeToUtf8Bytes(new MailBody(mail.HtmlBody, mail.TextBody), SqlDataAccess.Json))));

    /// <summary>[25-12-2026] Change 034: a mail with one file (encrypted here, as the body).</summary>
    public MailPacket Pack(MailContent mail, byte[] attachment, string attachmentName) =>
        Pack(mail) with { Attachment = Convert.ToBase64String(crypto.Encrypt(attachment)), AttachmentName = attachmentName };

    /// <summary>Queues a mail for one person. Best effort: a mail problem never fails the action that asked for it.</summary>
    public async Task TryAddAsync(string domain, int userId, MailContent mail, CancellationToken ct)
    {
        try
        {
            var result = await db.ExecuteAsync<JsonElement>(domain, Procedure, "add", new { userId, mail = Pack(mail) }, ct);
            if (result.IsSuccess) Wake();
            else logger.LogWarning("Mail {Template} was not queued ({Code})", mail.TemplateKey, result.Code);
        }
        catch (DataAccessException)
        {
            logger.LogWarning("Mail {Template} was not queued: the database can't be reached", mail.TemplateKey);
        }
    }

    /// <summary>A mail was queued (here or by a procedure): send it now.</summary>
    public void Wake() => _wake.Writer.TryWrite(true);

    /// <summary>Waits for <see cref="Wake"/>, at most <paramref name="max"/>.</summary>
    internal async Task WaitAsync(TimeSpan max, CancellationToken stop)
    {
        using var round = CancellationTokenSource.CreateLinkedTokenSource(stop);
        round.CancelAfter(max);
        try { await _wake.Reader.ReadAsync(round.Token); }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested) { /* time for the regular round */ }
    }
}
