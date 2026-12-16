using Microsoft.AspNetCore.SignalR;
using TNServicesApp_API.Common.Http;
using TNServicesApp_API.Common.Security;

namespace TNServicesApp_API.Common.Realtime;

/// <summary>Use this from any service/controller to push to browsers. Best effort: never throws.</summary>
public interface IRealtimeNotifier
{
    /// <summary>Tells the session's tabs that it is over and closes their sockets.</summary>
    Task SessionEndedAsync(Guid sessionId, string code);
    /// <summary>Called right after a NEW login: every connection still open for that person belongs to an old session.</summary>
    Task SessionReplacedAsync(string domain, string userId);
    Task NotifyUserAsync(string domain, string userId, NotificationMessage message);
    Task NotifyDomainAsync(string domain, NotificationMessage message);
}

public sealed class RealtimeNotifier(
    IHubContext<NotificationHub, INotificationClient> hub,
    LiveConnections live,
    ISessionValidator sessions,
    ILogger<RealtimeNotifier> logger) : IRealtimeNotifier
{
    public Task SessionEndedAsync(Guid sessionId, string code) =>
        EndAsync(live.Find(c => c.SessionId == sessionId), code);

    public Task SessionReplacedAsync(string domain, string userId)
    {
        var old = live.Find(c => c.Domain == domain && c.UserId == userId);
        // [16-12-2026] HTTP refuses the old sessions at once too (an "active" answer could stay cached for 10 s)
        sessions.MarkEnded(old.Select(c => c.SessionId), ErrorCodes.SessionReplaced);
        return EndAsync(old, ErrorCodes.SessionReplaced);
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
