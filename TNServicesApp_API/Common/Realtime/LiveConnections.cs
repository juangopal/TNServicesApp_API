using System.Collections.Concurrent;

namespace TNServicesApp_API.Common.Realtime;

/// <summary>One open socket = one browser tab of a signed-in person.</summary>
public sealed record LiveConnection(
    string Id, string Domain, string UserId, Guid SessionId, string Name, string Role,
    string Transport, DateTime ConnectedAt, Action Close);

/// <summary>A person with at least one open tab (what administrators see).</summary>
public sealed record OnlinePerson(string Name, string Email, string Role, int Tabs, DateTime Since);

public sealed record OnlineNow(int Total, IReadOnlyList<OnlinePerson> People);

/// <summary>
/// [16-12-2026] Who is connected to the WebSocket right now. In memory: adding and removing are O(1); the list is only
/// scanned on sign-in, sign-out and when an administrator looks at it. Each API server knows its own connections.
/// </summary>
public sealed class LiveConnections
{
    private const int MaxListed = 100;   // keeps the answer small; Total is always exact

    private readonly ConcurrentDictionary<string, LiveConnection> _open = new();

    public int Count => _open.Count;

    public void Add(LiveConnection connection) => _open[connection.Id] = connection;

    public LiveConnection? Remove(string connectionId) => _open.TryRemove(connectionId, out var c) ? c : null;

    public List<LiveConnection> Find(Func<LiveConnection, bool> match) =>
        _open.Where(x => match(x.Value)).Select(x => x.Value).ToList();

    /// <summary>People online in ONE service, newest first (several tabs of one person = one row).</summary>
    public OnlineNow Online(string domain)
    {
        var people = Find(c => c.Domain == domain)
            .GroupBy(c => c.UserId)
            .Select(tabs => new OnlinePerson(tabs.First().Name, tabs.Key, tabs.First().Role, tabs.Count(), tabs.Min(c => c.ConnectedAt)))
            .OrderByDescending(p => p.Since)
            .ToList();
        return new OnlineNow(people.Count, people.Take(MaxListed).ToList());
    }
}
