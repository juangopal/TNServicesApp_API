using System.Text.Json;
using System.Threading.Channels;
using TNServicesApp_API.Common.Realtime;
using TNServicesApp_API.Common.Security;
using TNServicesApp_API.Domains.Education.Repositories;

namespace TNServicesApp_API.Domains.Education;

/// <summary>
/// [02-01-2027] New (change 069; owner: "also show that back up(data recovery process is on) functionality is being started in the
/// settings page of dev only and also make sure the minutes are customizable through settings page by dev only"). Data recovery:
/// while the Developer has it on (Settings > Data recovery, dbo.Settings BackupOn) this makes, through TNS_SP_Backup,
///   - a full backup when there is none since the switch-on, then each night at 01:00 India time;
///   - a log backup every BackupLogMinutes minutes (5 to 60, Settings) after the last backup.
/// SQL Server Express has no SQL Agent, so the API keeps the time. It sleeps until the next backup is due, and no timer runs while
/// data recovery is off. Wake() = plan again now (switched on or off, the minutes saved). A backup that didn't work is tried again
/// after 5 minutes. After each backup the Developer's open Settings page hears it ("backup"): no page asks the server for the status.
/// One API server (as for the mail); a second one would still be held back by the procedure's lock and its one-minute rule.
/// </summary>
public sealed class BackupWorker(IEducationRegistryRepository registry, IRealtimeNotifier realtime, ILogger<BackupWorker> logger)
    : BackgroundService
{
    private static readonly TimeSpan Retry = TimeSpan.FromMinutes(5);     // the database couldn't be reached, or a backup failed
    private static readonly TimeSpan India = TimeSpan.FromMinutes(330);   // the nightly full backup is at 01:00 India time (no summer time)

    // Capacity 1, extra signals dropped: any number of wake-ups while busy = one more round
    private readonly Channel<bool> _wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    {
        FullMode = BoundedChannelFullMode.DropWrite,
        SingleReader = true
    });

    public void Wake() => _wake.Writer.TryWrite(true);

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            TimeSpan? wait;
            try { wait = await RoundAsync(stop); }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                logger.LogWarning("Data recovery: the next backup couldn't be planned; tried again in 5 minutes: {Problem}", ex.Message);
                wait = Retry;
            }
            if (wait <= TimeSpan.Zero) continue;   // the next backup is due already

            using var round = CancellationTokenSource.CreateLinkedTokenSource(stop);
            if (wait is { } w) round.CancelAfter(w);   // null: off, only Wake() starts it again
            try { await _wake.Reader.ReadAsync(round.Token); }
            catch (OperationCanceledException) when (!stop.IsCancellationRequested) { /* a backup is due */ }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>One round: the backup that is due, if any. Answers how long to sleep (null = data recovery is off).</summary>
    private async Task<TimeSpan?> RoundAsync(CancellationToken stop)
    {
        var plan = await registry.BackupAsync("plan", new { }, stop);
        if (!plan.IsSuccess) return Retry;
        var p = plan.Data;
        if (!p.GetProperty("isOn").GetBoolean()) return null;

        var now = DateTimeOffset.UtcNow;
        var lastFull = Time(p, "lastFullAt");
        var lastLog = Time(p, "lastLogAt");
        var fullDue = lastFull is { } f ? NextNight(f) : now;   // none since the switch-on: at once
        var logDue = ((lastLog > lastFull ? lastLog : lastFull) ?? now).AddMinutes(p.GetProperty("logMinutes").GetInt32());
        var kind = fullDue <= now ? "full" : logDue <= now ? "log" : null;
        if (kind is null) return (fullDue < logDue ? fullDue : logDue) - now;

        var run = await registry.BackupAsync("run", new { kind }, stop);
        if (!run.IsSuccess) return Retry;
        var r = run.Data;
        if (r.TryGetProperty("skipped", out var skipped))   // off meanwhile, just made, or another server is making one
            return skipped.GetString() == "off" ? null : TimeSpan.FromMinutes(1);

        var made = r.GetProperty("kind").GetString();
        var ok = r.GetProperty("ok").GetBoolean();
        if (ok) logger.LogInformation("Data recovery: a {Kind} backup was made ({File}).", made, r.GetProperty("file").GetString());
        else logger.LogWarning("Data recovery: a {Kind} backup didn't work; tried again in 5 minutes: {Problem}", made,
                               r.TryGetProperty("problem", out var problem) ? problem.GetString() : null);
        await realtime.ChangedAsync(DomainCodes.Education, new ChangedMessage("backup"));   // the Developer's open Settings page
        return ok ? TimeSpan.Zero : Retry;
    }

    private static DateTimeOffset? Time(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetDateTimeOffset() : null;

    /// <summary>The first 01:00 India time after the last full backup.</summary>
    private static DateTimeOffset NextNight(DateTimeOffset lastFull)
    {
        var local = lastFull.ToOffset(India);
        var night = new DateTimeOffset(local.Date.AddHours(1), India);
        return night > local ? night : night.AddDays(1);
    }
}
