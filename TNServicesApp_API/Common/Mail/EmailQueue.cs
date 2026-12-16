using System.Threading.Channels;

namespace TNServicesApp_API.Common.Mail;

public sealed record EmailMessage(string ToEmail, string? ToName, string Subject, string HtmlBody, string TextBody, string TemplateKey);

/// <summary>
/// One waiting e-mail. [16-12-2026] The Id stays the same on every retry and is sent as Brevo's idempotency key,
/// so a retry after a lost answer can't deliver the mail twice.
/// </summary>
public sealed class OutboxItem(EmailMessage message)
{
    public Guid Id { get; } = Guid.NewGuid();
    public EmailMessage Message { get; } = message;
    public int Attempts { get; set; }
}

/// <summary>
/// Queue an e-mail from anywhere (controllers, domain services) without waiting for the provider.
/// In-memory and bounded (no outbox table exists in the domain databases): O(1) enqueue,
/// memory capped at <see cref="EmailQueue.Capacity"/> messages. Trade-off: mail still queued when the API
/// restarts is lost — acceptable for notifications; add a DB outbox if mail ever becomes critical.
/// </summary>
public interface IEmailQueue
{
    /// <summary>false when the queue is full (the caller's action still succeeds; only the mail is skipped).</summary>
    bool Enqueue(EmailMessage message);
}

public sealed class EmailQueue(ILogger<EmailQueue> logger) : IEmailQueue
{
    public const int Capacity = 1000;

    private readonly Channel<OutboxItem> _channel = Channel.CreateBounded<OutboxItem>(new BoundedChannelOptions(Capacity)
    {
        // [16-12-2026] was DropWrite: TryWrite then answers "true" even when it drops the mail, so a full queue went unnoticed.
        // With Wait, TryWrite never waits; it answers "false" when full.
        FullMode = BoundedChannelFullMode.Wait,
        SingleReader = true,
        SingleWriter = false
    });

    internal ChannelReader<OutboxItem> Reader => _channel.Reader;

    public bool Enqueue(EmailMessage message) => Write(new OutboxItem(message));

    /// <summary>Also used by the worker to put a message back for a retry.</summary>
    internal bool Write(OutboxItem item)
    {
        if (_channel.Writer.TryWrite(item)) return true;
        logger.LogWarning("Mail queue is full; {Template} {EmailId} was not queued", item.Message.TemplateKey, item.Id);
        return false;
    }
}
