using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.AspNetCore.SignalR;
using TNServicesApp_API.Common.Data;
using TNServicesApp_API.Common.Http;

namespace TNServicesApp_API.Common.Realtime;

/// <summary>
/// [18-12-2026] New. Who is online, kept as periods in each domain database (dbo.UserConnections, procedure TNS_SP_Connections),
/// and the live PUSH of every change to the people allowed to see that person (User management page). Nobody asks again and
/// again: the WebSocket already tells this server the moment a tab connects or goes away.
/// - A person's FIRST socket opens a period. More tabs, a page reload or a token refresh open nothing new.
/// - When the LAST socket closes, the period ends after a 30 s wait (a reload or a refresh reconnects within it); the end
///   saved is the moment the last socket closed.
/// - Sign-out, a sign-in on another device or an ended session end it at once (<see cref="RealtimeNotifier"/>).
/// - Start: periods an earlier run left open (crash) are closed as "lost". Normal stop: open periods end now.
/// - Every night at 02:00 India time: periods older than the setting ConnectionHistoryDays (35) are removed.
/// One small entry per online person; the changes of one person run one at a time (its own gate), different people in
/// parallel. Database calls happen only when someone comes online or goes offline. One API server knows its own sockets
/// (docs/DEPLOYMENT_GUIDE.txt part B: one server; [26-12-2026] file renamed).
/// </summary>
public sealed class PresenceTracker(
    IDataAccess db,
    IDomainRegistry domains,
    IHubContext<NotificationHub, INotificationClient> hub,
    ILogger<PresenceTracker> logger) : BackgroundService
{
    // [02-01-2027] change 060: procedure names without numbers (was TNS_014_SP_Connections)
    public const string Procedure = "dbo.TNS_SP_Connections";
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(30);   // a reload / token refresh reconnects within it
    private static readonly TimeSpan Retry = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan India = TimeSpan.FromMinutes(330);  // UTC + 5:30 all year

    private readonly ConcurrentDictionary<(string Domain, int UserId), Person> _people = new();
    private readonly DateTime _startedAt = DateTime.UtcNow;              // periods that began before this aren't ours
    private readonly CancellationTokenSource _stopping = new();

    private sealed class Person
    {
        public readonly SemaphoreSlim Gate = new(1, 1);
        public int Sockets;
        public long? ConnectionId;      // the open period in the database (null = none)
        public Guid SessionId;          // session of the newest socket: sign-out finds the person by it
        public DateTime LastClosedAt;   // when the last socket went away
        public int Version;             // changes with every socket; a waiting close checks it is still the latest
        public bool Removed;            // taken out of the dictionary: a new socket must use a fresh entry
    }

    private sealed record Period(long ConnectionId, int UserId, DateTimeOffset StartedAt, DateTimeOffset? EndedAt,
                                 string? EndReason, string? Device, int[] Viewers);

    /// <summary>Why the period ended, from the code the session ended with.</summary>
    public static string ReasonFor(string code) => code switch
    {
        ErrorCodes.SessionEnded => "signed_out",
        ErrorCodes.SessionReplaced => "replaced",
        _ => "session_ended",
    };

    /// <summary>A socket of this person is ready (hub). Never throws.</summary>
    public async Task ConnectedAsync(string domain, int userId, Guid sessionId)
    {
        while (true)
        {
            var p = _people.GetOrAdd((domain, userId), _ => new Person());
            await p.Gate.WaitAsync();
            try
            {
                if (p.Removed) continue;   // closed and taken out a moment ago: use a fresh entry
                p.Sockets++;
                p.Version++;               // a close waiting for the grace time is now cancelled
                p.SessionId = sessionId;
                if (p.ConnectionId is null) await OpenAsync(domain, userId, p);
                return;
            }
            finally
            {
                p.Gate.Release();
            }
        }
    }

    /// <summary>A socket of this person closed (hub). The period ends after the grace time if no socket comes back.</summary>
    public async Task DisconnectedAsync(string domain, int userId)
    {
        if (!_people.TryGetValue((domain, userId), out var p)) return;
        int version;
        await p.Gate.WaitAsync();
        try
        {
            if (p.Removed || p.Sockets == 0 || --p.Sockets > 0) return;
            p.LastClosedAt = DateTime.UtcNow;
            version = ++p.Version;
        }
        finally
        {
            p.Gate.Release();
        }
        _ = CloseLaterAsync(domain, userId, p, version, "closed", Grace);
    }

    /// <summary>Sign-out, sign-in elsewhere or an ended session: the period ends now, with that reason.</summary>
    public async Task EndSessionAsync(Guid sessionId, string reason)
    {
        foreach (var (key, p) in _people)   // one entry per online person; sign-outs are rare
        {
            if (p.SessionId != sessionId) continue;
            await p.Gate.WaitAsync();
            try
            {
                if (!p.Removed && p.SessionId == sessionId) await CloseAsync(key.Domain, key.UserId, p, reason, DateTime.UtcNow);
            }
            finally
            {
                p.Gate.Release();
            }
        }
    }

    private async Task OpenAsync(string domain, int userId, Person p)
    {
        try
        {
            var r = await db.ExecuteAsync<Period>(domain, Procedure, "open", new { userId, sessionId = p.SessionId }, CancellationToken.None);
            if (r.IsSuccess && r.Data is { } period)
            {
                p.ConnectionId = period.ConnectionId;
                logger.LogInformation("Online period {ConnectionId} OPENED: user {UserId} ({Domain})", period.ConnectionId, userId, domain);
                await PushAsync(domain, period, online: true);
            }
            else logger.LogWarning("Online period not opened for user {UserId} ({Domain}): {Code}", userId, domain, r.Code);
        }
        catch (Exception ex)
        {
            // the next socket of this person tries again; a database outage signs everyone out anyway
            logger.LogWarning(ex is DataAccessException ? null : ex, "Online period not opened for user {UserId} ({Domain}): database not reachable", userId, domain);
        }
    }

    private async Task CloseLaterAsync(string domain, int userId, Person p, int version, string reason, TimeSpan wait)
    {
        try
        {
            await Task.Delay(wait, _stopping.Token);
        }
        catch (OperationCanceledException)
        {
            return;   // the API is stopping: StopAsync closes every open period
        }
        await p.Gate.WaitAsync();
        try
        {
            if (!p.Removed && p.Version == version && p.Sockets == 0) await CloseAsync(domain, userId, p, reason, p.LastClosedAt);
        }
        finally
        {
            p.Gate.Release();
        }
    }

    /// <summary>Runs inside the person's gate.</summary>
    private async Task CloseAsync(string domain, int userId, Person p, string reason, DateTime endedAt)
    {
        if (p.ConnectionId is { } id)
        {
            try
            {
                var r = await db.ExecuteAsync<Period>(domain, Procedure, "close", new { connectionId = id, endReason = reason, endedAt }, CancellationToken.None);
                if (r.IsSuccess && r.Data is { } period)
                {
                    logger.LogInformation("Online period {ConnectionId} CLOSED ({Reason}): user {UserId} ({Domain})", id, reason, userId, domain);
                    await PushAsync(domain, period, online: false);
                }
                else if (r.Code != ErrorCodes.NotFound)   // NOT_FOUND = already closed (e.g. at start-up): nothing to do
                    logger.LogWarning("Online period {ConnectionId} not closed: {Code}", id, r.Code);
            }
            catch (Exception ex)
            {
                // keep it and try again: the end time stays the moment the person left
                logger.LogWarning(ex is DataAccessException ? null : ex, "Online period {ConnectionId} not closed (database); trying again in {Seconds} s", id, Retry.TotalSeconds);
                if (p.Sockets == 0)
                {
                    p.LastClosedAt = endedAt;
                    _ = CloseLaterAsync(domain, userId, p, ++p.Version, reason, Retry);
                }
                return;
            }
        }
        p.ConnectionId = null;
        if (p.Sockets > 0) return;   // sockets of an ended session are still closing; a new one opens a new period
        p.Removed = true;
        _people.TryRemove(KeyValuePair.Create((domain, userId), p));
    }

    /// <summary>Only to the people who may see this person (the database answers who, from TNS_FN_ManageableUsers).</summary>
    private async Task PushAsync(string domain, Period period, bool online)
    {
        if (period.Viewers.Length == 0) return;
        try
        {
            var groups = Array.ConvertAll(period.Viewers, v => NotificationHub.UserGroup(domain, v.ToString(CultureInfo.InvariantCulture)));
            await hub.Clients.Groups(groups).Presence(new PresenceMessage(period.UserId, period.ConnectionId, online,
                period.StartedAt, period.EndedAt, period.EndReason, period.Device));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Online status push failed");   // best effort: the page shows it at its next load
        }
    }

    // ── start-up, nightly clean-up, stop ────────────────────────────────────────────────────────────────────────

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        try
        {
            // 1. periods an earlier run left open (it stopped without closing them) end as "lost"; retried until done
            var left = new List<string>(domains.EnabledCodes);
            while (true)
            {
                for (var i = left.Count - 1; i >= 0; i--)
                    if (await CallAsync(left[i], "close-open", new { startedBefore = _startedAt }, stop)) left.RemoveAt(i);
                if (left.Count == 0) break;
                await Task.Delay(Retry, stop);
            }
            // 2. every night at 02:00 India time: periods older than ConnectionHistoryDays are removed
            while (true)
            {
                await Task.Delay(UntilNextCleanUp(DateTime.UtcNow), stop);
                foreach (var domain in domains.EnabledCodes) await CallAsync(domain, "clean", new { }, stop);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // stopping
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await _stopping.CancelAsync();   // closes waiting for the grace time give up: everything is closed here
        await base.StopAsync(cancellationToken);
        var now = DateTime.UtcNow;
        foreach (var domain in domains.EnabledCodes)
            await CallAsync(domain, "close-open", new { startedBefore = now.AddSeconds(2), endedAt = now }, cancellationToken);
        _people.Clear();
    }

    /// <returns>false only when the database could not be reached (worth another try).</returns>
    private async Task<bool> CallAsync(string domain, string queryType, object input, CancellationToken ct)
    {
        try
        {
            var r = await db.ExecuteRawAsync(domain, Procedure, queryType, input, ct);
            logger.LogInformation("Online history {QueryType} ({Domain}): {Answer}", queryType, domain, r.Json);
            return true;
        }
        catch (DataAccessException)
        {
            logger.LogWarning("Online history {QueryType} ({Domain}) waits: database not reachable", queryType, domain);
            return false;
        }
    }

    /// <summary>Time left until the next 02:00 India time (a quiet hour).</summary>
    internal static TimeSpan UntilNextCleanUp(DateTime utcNow)
    {
        var india = utcNow + India;
        var next = india.Date.AddHours(2);
        if (next <= india) next = next.AddDays(1);
        return next - india;
    }

    public override void Dispose()
    {
        _stopping.Dispose();
        base.Dispose();
    }
}
