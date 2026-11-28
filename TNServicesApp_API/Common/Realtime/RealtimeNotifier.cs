using Microsoft.AspNetCore.SignalR;
using TNServicesApp_API.Common.Http;

namespace TNServicesApp_API.Common.Realtime;

/// <summary>Use this from any service/controller to push to browsers. Best effort: never throws.</summary>
public interface IRealtimeNotifier
{
    Task SessionEndedAsync(IReadOnlyCollection<Guid> sessionIds, string code);
    /// <summary>Called right after a NEW login: every connection still open for that person belongs to an old session.</summary>
    Task SessionReplacedAsync(string domain, string userId);
    Task NotifyUserAsync(string domain, string userId, NotificationMessage message);
    Task NotifyDomainAsync(string domain, NotificationMessage message);
}

public sealed class RealtimeNotifier(IHubContext<NotificationHub, INotificationClient> hub, ILogger<RealtimeNotifier> logger)
    : IRealtimeNotifier
{
    public Task SessionEndedAsync(IReadOnlyCollection<Guid> sessionIds, string code) =>
        sessionIds.Count == 0
            ? Task.CompletedTask
            : SafeAsync(() => hub.Clients.Groups(sessionIds.Select(NotificationHub.SessionGroup).ToList())
                                 .SessionEnded(new SessionEndedMessage(code, ErrorCodes.MessageFor(code))));

    public Task SessionReplacedAsync(string domain, string userId) =>
        SafeAsync(() => hub.Clients.Group(NotificationHub.UserGroup(domain, userId))
                           .SessionEnded(new SessionEndedMessage(ErrorCodes.SessionReplaced, ErrorCodes.MessageFor(ErrorCodes.SessionReplaced))));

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
