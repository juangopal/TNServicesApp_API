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
    IOptions<BrevoOptions> brevo,
    MailMonitor monitor,
    ILogger<EmailDispatcherWorker> logger) : BackgroundService
{
    private readonly EmailOptions _o = options.Value;
    private DateTime _day;
    private int _sentToday;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // [16-12-2026] start-up check: the log says "Mail CONNECTED", "Mail NOT CONNECTED" or "Mail is OFF"
        var configured = brevo.Value.IsConfigured;
        if (configured) monitor.CheckAfter(TimeSpan.Zero);
        else logger.LogWarning("Mail is OFF: Brevo:ApiKey is not configured. Queued messages are discarded.");

        try
        {
            await foreach (var item in queue.Reader.ReadAllAsync(stoppingToken))
            {
                if (!configured) continue;
                try
                {
                    await WaitForDailyLimitAsync(stoppingToken);
                    await SendOneAsync(item, stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Mail {EmailId} could not be processed", item.Id);
                }
            }
        }
        catch (OperationCanceledException) { /* shutting down */ }
    }

    /// <summary>
    /// [16-12-2026] Pauses the whole worker until tomorrow (UTC) once today's limit is used. Before, every extra mail got
    /// its own timer outside the queue, so memory had no upper limit; now the rest simply waits in the bounded queue.
    /// </summary>
    private async Task WaitForDailyLimitAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        if (now.Date != _day) (_day, _sentToday) = (now.Date, 0);
        if (_sentToday < _o.DailyLimit) return;

        logger.LogWarning("Mail PAUSED: daily limit reached; sending continues tomorrow (UTC)");
        await Task.Delay(_day.AddDays(1) - now + TimeSpan.FromMinutes(1), ct);
        (_day, _sentToday) = (DateTime.UtcNow.Date, 0);
    }

    private async Task SendOneAsync(OutboxItem item, CancellationToken ct)
    {
        item.Attempts++;
        SendResult result;
        using (var scope = scopes.CreateScope())   // typed HttpClient per message → handler rotation keeps DNS fresh
            result = await scope.ServiceProvider.GetRequiredService<IEmailSender>().SendAsync(item, ct);

        switch (result.Outcome)
        {
            case SendOutcome.Sent:
                _sentToday++;
                // [16-12-2026] "accepted" is not "delivered": MailMonitor asks Brevo a few seconds later whether it arrived
                logger.LogInformation("Mail ACCEPTED by Brevo: {Template} {EmailId}, {Detail}", item.Message.TemplateKey, item.Id, result.Detail ?? "by an earlier try");
                monitor.Accepted(item, result.Detail);
                break;

            case SendOutcome.LimitReached:          // [16-12-2026] Brevo says the quota is used: pause, and don't count this try
                _sentToday = _o.DailyLimit;
                item.Attempts--;
                queue.Write(item);
                break;

            case SendOutcome.RetryLater when item.Attempts < _o.MaxAttempts:
                // base * 2^(attempt-1), capped at 6 hours
                var delay = TimeSpan.FromSeconds(Math.Min(21_600, _o.RetryBaseDelaySeconds * Math.Pow(2, item.Attempts - 1)));
                logger.LogWarning("Mail {EmailId} not sent ({Reason}); try {Next} of {Max} in {Seconds} s",
                    item.Id, result.Detail, item.Attempts + 1, _o.MaxAttempts, delay.TotalSeconds);
                monitor.Failed(item, result.Detail, dropped: false);
                _ = Task.Delay(delay, ct).ContinueWith(_ => queue.Write(item), TaskContinuationOptions.OnlyOnRanToCompletion);   // doesn't hold up other messages
                break;

            default:
                logger.LogError("Mail {EmailId} DROPPED after {Attempts} attempt(s): {Reason}", item.Id, item.Attempts, result.Detail);
                monitor.Failed(item, result.Detail, dropped: true);
                break;
        }
    }
}
