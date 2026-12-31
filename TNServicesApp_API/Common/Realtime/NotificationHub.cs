using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Connections.Features;
using Microsoft.AspNetCore.SignalR;
using TNServicesApp_API.Common.Security;

namespace TNServicesApp_API.Common.Realtime;

/// <summary>
/// WebSocket hub (SignalR — built into ASP.NET Core, free).
/// Server → client only for now: clients cannot invoke methods, which keeps
/// the attack surface at zero. Each connection joins:
///   user:{domain}:{userId} — everything for that person (ids are unique only WITHIN a domain DB)
///   domain:{code}          — broadcasts inside one service (future messaging)
/// [16-12-2026] Every connection is also kept in <see cref="LiveConnections"/> (open sockets) and written to the log.
/// [18-12-2026] ...and counted by <see cref="PresenceTracker"/>: a person's first socket starts an online period, the last
/// one ends it, and the people allowed to see that person get the change pushed (User management page; no asking again and again).
/// </summary>
[Authorize]
public sealed class NotificationHub(LiveConnections live, ISessionValidator sessions, PresenceTracker presence,
                                    ILogger<NotificationHub> logger)
    : Hub<INotificationClient>
{
    public const string Path = "/hubs/notifications";
    private const string Counted = "presence";   // [18-12-2026] marks a socket the tracker counted (so it is uncounted once)

    public static string UserGroup(string domain, string userId) => "user:" + domain + ":" + userId;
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

        // [16-12-2026] remember who this is
        var transport = Context.Features.Get<IHttpTransportFeature>()?.TransportType.ToString() ?? "Unknown";
        var me = new LiveConnection(Context.ConnectionId, domain, userId, sid.Value,
            user.Identity?.Name ?? "", user.GetRole() ?? "", transport, DateTime.UtcNow, Context.Abort);
        live.Add(me);

        try
        {
            // Checked AFTER Add: a sign-out at this very moment is either seen here or closes the connection itself
            if (!(await sessions.CheckAsync(domain, sid.Value, Context.ConnectionAborted)).IsActive)
            {
                Context.Abort();
                return;
            }

            await Task.WhenAll(
                Groups.AddToGroupAsync(me.Id, UserGroup(domain, userId)),
                Groups.AddToGroupAsync(me.Id, DomainGroup(domain)));

            // Tell the browser who the SERVER says is connected (shown in the profile menu)
            await Clients.Caller.Connected(new ConnectedMessage(me.Id, me.Name, me.UserId, me.Role, me.Domain, me.Transport, me.ConnectedAt));

            // [18-12-2026] online period (first socket of this person opens it); never throws
            if (user.GetAccountId() is { } accountId)
            {
                Context.Items[Counted] = accountId;
                await presence.ConnectedAsync(domain, accountId, sid.Value);
            }
        }
        catch
        {
            live.Remove(me.Id);   // SignalR skips OnDisconnectedAsync when this method fails
            throw;
        }

        logger.LogInformation("Socket CONNECTED: {User} ({Role}, {Domain}) via {Transport}, id {ConnectionId}. Open sockets: {Count}",
            me.UserId, me.Role, me.Domain, me.Transport, me.Id, live.Count);
    }

    // [16-12-2026] closed tab, sign-out, expired session or lost network
    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (live.Remove(Context.ConnectionId) is { } me)
        {
            logger.LogInformation("Socket DISCONNECTED: {User} ({Role}, {Domain}) after {Seconds} s, id {ConnectionId}. Open sockets: {Count}",
                me.UserId, me.Role, me.Domain, (int)(DateTime.UtcNow - me.ConnectedAt).TotalSeconds, me.Id, live.Count);
            // [18-12-2026] only a socket the tracker counted (a refused one never was); the last one ends the period
            if (Context.Items.TryGetValue(Counted, out var id) && id is int accountId)
                await presence.DisconnectedAsync(me.Domain, accountId);
        }
    }
}

/// <summary>Strongly typed client methods (names are what the browser listens for).</summary>
public interface INotificationClient
{
    Task Connected(ConnectedMessage message);   // [16-12-2026]
    Task SessionEnded(SessionEndedMessage message);
    Task Notification(NotificationMessage message);
    Task Presence(PresenceMessage message);   // [18-12-2026] User management page: someone came online / went offline
    Task Changed(ChangedMessage message);     // [21-12-2026] quiet (no toast): something was saved; open pages refresh what they show
}

/// <summary>[16-12-2026] First message on every connection. The same ConnectionId is in the API log.</summary>
public sealed record ConnectedMessage(string ConnectionId, string Name, string Email, string Role, string Domain, string Transport, DateTime ConnectedAt);

public sealed record SessionEndedMessage(string Code, string Message);

/// <summary>[21-12-2026] What changed: "students" (with its school + constituency, so each browser refreshes only for its own
/// area) or "lists" (subjects, ceremony, settings). Numbers only, never a person's details.</summary>
// [21-12-2026] By = who saved: their own pages refresh themselves, so they skip their own message (no second request)
// [24-12-2026] change 027: + HomeConstituencyId (a Coordinator under "results by home" follows where students live) and
// Kind "ceremony" (the ranking option / invitations changed: every page of every person refreshes)
// [27-12-2026] change 051: + Kind "signins" (the sign-in history was deleted: the sign-ins lists reload); change 052: + Kind
// "roles" (Settings > Accounts per role saved: the Settings card and the user forms reload, nothing else)
public sealed record ChangedMessage(string Kind, int? SchoolId = null, int? ConstituencyId = null, int? By = null, int? HomeConstituencyId = null);

public sealed record NotificationMessage(string Type, string Title, string? Body, DateTime At, object? Data = null);

/// <summary>
/// [18-12-2026] A person came online (Online, StartedAt, Device) or went offline (EndedAt, EndReason). Sent ONLY to the
/// people allowed to see that person (TNS_FN_ManageableUsers). ConnectionId is the period: the page uses it to skip a
/// change its last load already holds.
/// </summary>
public sealed record PresenceMessage(int UserId, long ConnectionId, bool Online, DateTimeOffset StartedAt, DateTimeOffset? EndedAt,
                                     string? EndReason, string? Device);
