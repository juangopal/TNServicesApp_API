using Microsoft.Extensions.Options;
using TNServicesApp_API.Common.Configuration;

namespace TNServicesApp_API.Common.Mail;

/// <summary>
/// Background sender. Waits on the queue (no polling, no CPU while idle), respects the
/// provider's daily limit and retries temporary failures with exponential back-off
/// (without blocking the next message). While Brevo isn't configured, queued mail is dropped
/// with a warning — nothing is sent and nothing is held in memory.
/// </summary>
public sealed class EmailDispatcherWorker(
    EmailQueue queue,
    IServiceScopeFactory scopes,
    IOptions<EmailOptions> options,
    ILogger<EmailDispatcherWorker> logger) : BackgroundService
{
    private readonly EmailOptions _o = options.Value;
    private DateOnly _day;
    private int _sentToday;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        bool configured;
        using (var scope = scopes.CreateScope())
            configured = scope.ServiceProvider.GetRequiredService<IEmailSender>().IsConfigured;

        if (!configured)
            logger.LogWarning("E-mail sending is DISABLED: Brevo:ApiKey is not configured. Queued messages are discarded.");

        try
        {
            await foreach (var item in queue.Reader.ReadAllAsync(stoppingToken))
            {
                if (!configured) continue;
                try
                {
                    await SendOneAsync(item, stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "E-mail {EmailId} could not be processed", item.EmailId);
                }
            }
        }
        catch (OperationCanceledException) { /* shutting down */ }
    }

    private async Task SendOneAsync(OutboxItem item, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (today != _day) { _day = today; _sentToday = 0; }

        if (_sentToday >= _o.DailyLimit)
        {
            logger.LogWarning("Daily e-mail limit ({Limit}) reached; message {EmailId} deferred to tomorrow", _o.DailyLimit, item.EmailId);
            RetryLater(item, DateTime.UtcNow.Date.AddDays(1).AddMinutes(5) - DateTime.UtcNow);
            return;
        }

        item.Attempts++;
        SendResult result;
        using (var scope = scopes.CreateScope())   // typed HttpClient per batch → handler rotation keeps DNS fresh
            result = await scope.ServiceProvider.GetRequiredService<IEmailSender>().SendAsync(item, ct);

        switch (result.Outcome)
        {
            case SendOutcome.Sent:
                _sentToday++;
                break;
            case SendOutcome.RetryLater when item.Attempts < _o.MaxAttempts:
                // base * 2^(attempt-1), capped at 6 hours
                var delay = TimeSpan.FromSeconds(Math.Min(21_600, _o.RetryBaseDelaySeconds * Math.Pow(2, item.Attempts - 1)));
                RetryLater(item, delay);
                break;
            default:
                logger.LogWarning("E-mail {EmailId} dropped after {Attempts} attempt(s): {Error}", item.EmailId, item.Attempts, result.Error);
                break;
        }
    }

    /// <summary>Re-queues after a delay without holding up other messages.</summary>
    private void RetryLater(OutboxItem item, TimeSpan delay)
    {
        _ = Task.Delay(delay < TimeSpan.Zero ? TimeSpan.Zero : delay).ContinueWith(_ => queue.Write(item), TaskScheduler.Default);
    }
}
