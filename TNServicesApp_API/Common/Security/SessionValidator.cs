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
/// Validates the session behind every authenticated request against the DOMAIN's own dbo.UserSessions
/// ([17-12-2026] TNS_SP_Auth 'session-active', one index read; was TNS_007 'is-session-active'). A positive answer is cached
/// for a few seconds and revocations done by this API are pushed into the cache instantly, so the DB sees ~1 lookup per
/// session per window instead of one per request (O(1) memory per session).
/// Session ids are GUIDs, unique across all domains, so one cache serves every domain.
/// </summary>
public sealed class SessionValidator(AuthStore store, IDomainRegistry domains, IMemoryCache cache, IOptions<AuthOptions> options)
    : ISessionValidator
{
    private readonly TimeSpan _activeTtl = TimeSpan.FromSeconds(options.Value.SessionCacheSeconds);
    private static readonly TimeSpan EndedTtl = TimeSpan.FromMinutes(2);

    private static string Key(Guid id) => "sess:" + id.ToString("N");

    public async ValueTask<SessionCheck> CheckAsync(string domain, Guid sessionId, CancellationToken ct)
    {
        if (cache.TryGetValue(Key(sessionId), out SessionCheck cached)) return cached;
        if (!domains.IsEnabled(domain)) return new SessionCheck(false, ErrorCodes.DomainUnavailable);

        string code;
        try
        {
            code = (await store.SessionActiveAsync(domain, sessionId, ct)).Code;
        }
        catch (DataAccessException)
        {
            code = ErrorCodes.DbError;
        }

        // [17-12-2026] the database now says WHY a session is over: replaced by a new sign-in, signed out, switched off...
        var check = code switch
        {
            ErrorCodes.Ok => new SessionCheck(true, ErrorCodes.Ok),
            ErrorCodes.SessionInvalid or ErrorCodes.SessionReplaced or ErrorCodes.SessionEnded
                or ErrorCodes.SessionRevoked or ErrorCodes.SessionExpired
                or ErrorCodes.SessionAccountChanged                                     // [18-12-2026] change 017
                or ErrorCodes.SessionAccessChanged                                      // [01-01-2027] change 054: menus changed
                or ErrorCodes.SessionPasswordChanged => new SessionCheck(false, code),  // [20-12-2026] change 019
            // [16-12-2026] a database outage is not a dead session: still refused (fail closed), but not cached
            _ => new SessionCheck(false, ErrorCodes.ServiceUnavailable)
        };
        if (check.Code == ErrorCodes.ServiceUnavailable) return check;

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
