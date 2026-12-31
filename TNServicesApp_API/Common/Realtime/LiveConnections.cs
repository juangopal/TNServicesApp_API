using System.Collections.Concurrent;

namespace TNServicesApp_API.Common.Realtime;

/// <summary>One open socket = one browser tab of a signed-in person.</summary>
public sealed record LiveConnection(
    string Id, string Domain, string UserId, Guid SessionId, string Name, string Role,
    string Transport, DateTime ConnectedAt, Action Close);

/// <summary>
/// [16-12-2026] Who is connected to the WebSocket right now. In memory: adding and removing are O(1); the list is only
/// scanned on sign-in and sign-out (to close a person's sockets). Each API server knows its own connections.
/// [18-12-2026] The "Online now" list for administrators (Online(), GET /api/realtime/online) was removed: the owner
/// dropped it from the profile card, and an unused endpoint listing staff e-mails is needless exposure.
/// </summary>
public sealed class LiveConnections
{
    private readonly ConcurrentDictionary<string, LiveConnection> _open = new();

    public int Count => _open.Count;

    public void Add(LiveConnection connection) => _open[connection.Id] = connection;

    public LiveConnection? Remove(string connectionId) => _open.TryRemove(connectionId, out var c) ? c : null;

    public List<LiveConnection> Find(Func<LiveConnection, bool> match) =>
        _open.Where(x => match(x.Value)).Select(x => x.Value).ToList();
}
