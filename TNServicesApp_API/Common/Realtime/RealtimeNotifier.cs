using Microsoft.AspNetCore.SignalR;
using TNServicesApp_API.Common.Http;
using TNServicesApp_API.Common.Security;

namespace TNServicesApp_API.Common.Realtime;

/// <summary>Use this from any service/controller to push to browsers. Best effort: never throws.</summary>
public interface IRealtimeNotifier
{
    /// <summary>Tells the session's tabs that it is over and closes their sockets.</summary>
    Task SessionEndedAsync(Guid sessionId, string code);
    /// <summary>[18-12-2026] Sessions the database just ended: refused at once on HTTP too, and their tabs told live.</summary>
    Task SessionsEndedAsync(IReadOnlyCollection<Guid> sessionIds, string code);
    /// <summary>Called right after a NEW login: every connection still open for that person belongs to an old session.</summary>
    Task SessionReplacedAsync(string domain, string userId);
    Task NotifyUserAsync(string domain, string userId, NotificationMessage message);
    Task NotifyDomainAsync(string domain, NotificationMessage message);
    Task ChangedAsync(string domain, ChangedMessage message);   // [21-12-2026] live update of open pages (quiet)
    /// <summary>[26-12-2026] Goes up with every ChangedAsync, before the pages hear it (the mail sender's too). An answer kept for a
    /// short while includes it, so a page told to refresh never gets one kept from before the change.</summary>
    int Changes { get; }
}

public sealed class RealtimeNotifier(
    IHubContext<NotificationHub, INotificationClient> hub,
    LiveConnections live,
    ISessionValidator sessions,
    PresenceTracker presence,
    ILogger<RealtimeNotifier> logger) : IRealtimeNotifier
{
    public async Task SessionEndedAsync(Guid sessionId, string code)
    {
        await EndAsync(live.Find(c => c.SessionId == sessionId), code);
        // [18-12-2026] the online period ends now, with why (signed out / signed in elsewhere / session ended)
        await presence.EndSessionAsync(sessionId, PresenceTracker.ReasonFor(code));
    }

    public async Task SessionsEndedAsync(IReadOnlyCollection<Guid> sessionIds, string code)
    {
        if (sessionIds.Count == 0) return;
        sessions.MarkEnded(sessionIds, code);   // an "active" answer could stay cached for 10 s
        foreach (var id in sessionIds) await SessionEndedAsync(id, code);
    }

    public async Task SessionReplacedAsync(string domain, string userId)
    {
        var old = live.Find(c => c.Domain == domain && c.UserId == userId);
        // [16-12-2026] HTTP refuses the old sessions at once too (an "active" answer could stay cached for 10 s)
        sessions.MarkEnded(old.Select(c => c.SessionId), ErrorCodes.SessionReplaced);
        await EndAsync(old, ErrorCodes.SessionReplaced);
        // [18-12-2026] their online period ends now ("replaced"); the new device's socket starts a new one
        foreach (var sid in old.Select(c => c.SessionId).Distinct()) await presence.EndSessionAsync(sid, "replaced");
    }

    /// <summary>[16-12-2026] The server closes the sockets itself; before, it only asked the browser to do it.</summary>
    private async Task EndAsync(List<LiveConnection> connections, string code)
    {
        if (connections.Count == 0) return;
        await SafeAsync(() => hub.Clients.Clients(connections.Select(c => c.Id))
                                 .SessionEnded(new SessionEndedMessage(code, ErrorCodes.MessageFor(code))));
        foreach (var c in connections) c.Close();
    }

    public Task NotifyUserAsync(string domain, string userId, NotificationMessage message) =>
        SafeAsync(() => hub.Clients.Group(NotificationHub.UserGroup(domain, userId)).Notification(message));

    public Task NotifyDomainAsync(string domain, NotificationMessage message) =>
        SafeAsync(() => hub.Clients.Group(NotificationHub.DomainGroup(domain)).Notification(message));

    /// <summary>[21-12-2026] Everyone signed in to the domain hears it; each browser keeps only what is in its own area.</summary>
    public Task ChangedAsync(string domain, ChangedMessage message)
    {
        // [02-01-2027] change 069: a backup ("backup", BackupWorker) changes no kept answer, so they aren't started over for it
        if (message.Kind != "backup") Interlocked.Increment(ref _changes);   // [26-12-2026] first: kept answers start over before any page asks again
        return SafeAsync(() => hub.Clients.Group(NotificationHub.DomainGroup(domain)).Changed(message));
    }

    private int _changes;   // [26-12-2026] see Changes
    public int Changes => Volatile.Read(ref _changes);

    private async Task SafeAsync(Func<Task> send)
    {
        try
        {
            await send();
        }
        catch (Exception ex)
        {
            // Real-time is best effort: the next HTTP call is rejected anyway.
            logger.LogWarning(ex, "Real-time push failed");
        }
    }
}
