using System.Threading.Channels;

namespace TNServicesApp_API.Common.Mail;

public sealed record EmailMessage(string ToEmail, string? ToName, string Subject, string HtmlBody, string? TextBody, string TemplateKey);

/// <summary>One queued e-mail as the sender sees it.</summary>
public sealed class OutboxItem
{
    public long EmailId { get; init; }
    public string ToEmail { get; init; } = string.Empty;
    public string? ToName { get; init; }
    public string Subject { get; init; } = string.Empty;
    public string? HtmlBody { get; init; }
    public string? TextBody { get; init; }
    public int Attempts { get; set; }
}

/// <summary>
/// Queue an e-mail from anywhere (controllers, domain services) without waiting for the provider.
/// In-memory and bounded (no outbox table exists in the domain databases): O(1) enqueue,
/// memory capped at <see cref="Capacity"/> messages. Trade-off: mail still queued when the API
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
    private long _nextId;

    private readonly Channel<OutboxItem> _channel = Channel.CreateBounded<OutboxItem>(new BoundedChannelOptions(Capacity)
    {
        FullMode = BoundedChannelFullMode.DropWrite,
        SingleReader = true,
        SingleWriter = false
    });

    internal ChannelReader<OutboxItem> Reader => _channel.Reader;

    public bool Enqueue(EmailMessage m) => Write(new OutboxItem
    {
        EmailId = Interlocked.Increment(ref _nextId),
        ToEmail = m.ToEmail,
        ToName = m.ToName,
        Subject = m.Subject,
        HtmlBody = m.HtmlBody,
        TextBody = m.TextBody
    });

    /// <summary>Re-queues a message for retry (used by the worker).</summary>
    internal bool Write(OutboxItem item)
    {
        if (_channel.Writer.TryWrite(item)) return true;
        logger.LogWarning("E-mail queue is full; message {EmailId} was not queued", item.EmailId);
        return false;
    }
}
