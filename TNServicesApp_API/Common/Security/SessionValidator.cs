using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using TNServicesApp_API.Common.Auth;
using TNServicesApp_API.Common.Configuration;
using TNServicesApp_API.Common.Data;
using TNServicesApp_API.Common.Http;

namespace TNServicesApp_API.Common.Security;

public readonly record struct SessionCheck(bool IsActive, string Code);

public interface ISessionValidator
{
    ValueTask<SessionCheck> CheckAsync(string domain, Guid sessionId, CancellationToken ct);
    /// <summary>Marks sessions dead in-process immediately (logout / refresh / revoke).</summary>
    void MarkEnded(IEnumerable<Guid> sessionIds, string code);
}

/// <summary>
/// Validates the session behind every authenticated request against the DOMAIN's own
/// UserSessions table (TNS_007 'is-session-active'). A positive answer is cached for a few
/// seconds and revocations done by this API are pushed into the cache instantly, so the DB
/// sees ~1 lookup per session per window instead of one per request (O(1) memory per session).
/// Session ids are GUIDs, unique across all domains, so one cache serves every domain.
/// </summary>
public sealed class SessionValidator(IStaffAuthStore store, IDomainRegistry domains, IMemoryCache cache, IOptions<AuthOptions> options)
    : ISessionValidator
{
    private readonly TimeSpan _activeTtl = TimeSpan.FromSeconds(options.Value.SessionCacheSeconds);
    private static readonly TimeSpan EndedTtl = TimeSpan.FromMinutes(2);

    private static string Key(Guid id) => "sess:" + id.ToString("N");

    public async ValueTask<SessionCheck> CheckAsync(string domain, Guid sessionId, CancellationToken ct)
    {
        if (cache.TryGetValue(Key(sessionId), out SessionCheck cached)) return cached;
        if (!domains.IsEnabled(domain)) return new SessionCheck(false, ErrorCodes.DomainUnavailable);

        bool? active;
        try
        {
            active = await store.IsSessionActiveAsync(domain, sessionId, ct);
        }
        catch (DataAccessException)
        {
            active = null;
        }
        // [16-12-2026] was SessionInvalid: a database outage is not a dead session. Still fail closed and not cached.
        if (active is null) return new SessionCheck(false, ErrorCodes.ServiceUnavailable);

        // TNS_007 reports only active / not active (no reason), so an ended session is "not valid".
        var check = active.Value ? new SessionCheck(true, ErrorCodes.Ok) : new SessionCheck(false, ErrorCodes.SessionInvalid);

        if (!check.IsActive || _activeTtl > TimeSpan.Zero)
            cache.Set(Key(sessionId), check, new MemoryCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = check.IsActive ? _activeTtl : EndedTtl,
                Size = 1
            });

        return check;
    }

    public void MarkEnded(IEnumerable<Guid> sessionIds, string code)
    {
        foreach (var id in sessionIds)
            cache.Set(Key(id), new SessionCheck(false, code),
                      new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = EndedTtl, Size = 1 });
    }
}
