using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using TNServicesApp_API.Common.Configuration;

namespace TNServicesApp_API.Common.Security;

/// <summary>
/// Account lockout after repeated wrong passwords, kept in memory per (domain, login)
/// because the domain tables have no lockout columns. O(1) per attempt, bounded memory
/// (each entry Size = 1 and expires). Unknown logins are counted exactly like real ones,
/// so the lockout can't be used to discover which e-mails exist.
/// Limits: resets when the API restarts and is per server instance — the per-IP login
/// rate limit stays in force on top of it.
/// </summary>
public sealed class LoginThrottle(IMemoryCache cache, IOptions<AuthOptions> options)
{
    private readonly AuthOptions _o = options.Value;
    private sealed class Counter { public int Failures; }

    private static string CountKey(string domain, string login) => $"lf:{domain}:{login}";
    private static string LockKey(string domain, string login) => $"lk:{domain}:{login}";

    public bool IsLocked(string domain, string login) => cache.TryGetValue(LockKey(domain, login), out _);

    /// <summary>Records a failure; returns true when this failure locks the account.</summary>
    public bool RegisterFailure(string domain, string login)
    {
        var counter = cache.GetOrCreate(CountKey(domain, login), e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(_o.LockoutMinutes);
            e.Size = 1;
            return new Counter();
        })!;

        if (Interlocked.Increment(ref counter.Failures) < _o.MaxFailedAttempts) return false;

        cache.Remove(CountKey(domain, login));
        cache.Set(LockKey(domain, login), true, new MemoryCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(_o.LockoutMinutes),
            Size = 1
        });
        return true;
    }

    /// <summary>
    /// Forgets the wrong passwords. [17-12-2026] Also lifts a lock: after forgot password the person proved the mailbox
    /// and the guessed password no longer exists (was: only the count, so the new password stayed locked for 15 min).
    /// </summary>
    public void Reset(string domain, string login)
    {
        cache.Remove(CountKey(domain, login));
        cache.Remove(LockKey(domain, login));
    }
}
