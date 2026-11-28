using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using TNServicesApp_API.Common.Security;

namespace TNServicesApp_API.Common.Realtime;

/// <summary>
/// WebSocket hub (SignalR — built into ASP.NET Core, free).
/// Server → client only for now: clients cannot invoke methods, which keeps
/// the attack surface at zero. Each connection joins:
///   user:{domain}:{userId} — everything for that person (ids are unique only WITHIN a domain DB)
///   session:{sid}          — used to end exactly one session (logout)
///   domain:{code}          — broadcasts inside one service (future messaging)
/// </summary>
[Authorize]
public sealed class NotificationHub : Hub<INotificationClient>
{
    public const string Path = "/hubs/notifications";

    public static string UserGroup(string domain, string userId) => "user:" + domain + ":" + userId;
    public static string SessionGroup(Guid sid) => "session:" + sid.ToString("N");
    public static string DomainGroup(string domain) => "domain:" + domain;

    public override async Task OnConnectedAsync()
    {
        var user = Context.User!;
        var userId = user.GetUserId();
        var sid = user.GetSessionId();
        var domain = user.GetDomain();
        if (userId is null || sid is null || domain is null)
        {
            Context.Abort();
            return;
        }

        await Task.WhenAll(
            Groups.AddToGroupAsync(Context.ConnectionId, UserGroup(domain, userId)),
            Groups.AddToGroupAsync(Context.ConnectionId, SessionGroup(sid.Value)),
            Groups.AddToGroupAsync(Context.ConnectionId, DomainGroup(domain)));

        await base.OnConnectedAsync();
    }
}

/// <summary>Strongly typed client methods (names are what the browser listens for).</summary>
public interface INotificationClient
{
    Task SessionEnded(SessionEndedMessage message);
    Task Notification(NotificationMessage message);
}

public sealed record SessionEndedMessage(string Code, string Message);

public sealed record NotificationMessage(string Type, string Title, string? Body, DateTime At, object? Data = null);
