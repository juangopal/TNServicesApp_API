using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using TNServicesApp_API.Common.Configuration;
using TNServicesApp_API.Common.Data;
using TNServicesApp_API.Common.Http;
using TNServicesApp_API.Common.Realtime;
using TNServicesApp_API.Common.Security;

namespace TNServicesApp_API.Common.Auth;

public readonly record struct AuthOutcome(string Code, SessionInfo? Session = null, IssuedToken? Token = null)
{
    public bool Succeeded => Code == ErrorCodes.Ok;
}

public interface IAuthService
{
    Task<AuthOutcome> LoginAsync(LoginRequest request, HttpContext http, CancellationToken ct);
    Task<AuthOutcome> RefreshAsync(ClaimsPrincipal user, HttpContext http, CancellationToken ct);
    Task LogoutAsync(HttpContext http, CancellationToken ct);
    SessionInfo? GetSession(ClaimsPrincipal user);
}

/// <summary>
/// The single sign-in for every domain. The chosen domain decides WHICH database is used
/// (each domain has its own Staff_Profile + UserSessions). Rules enforced here:
/// - one active session per staff member (TNS_007 'login' ends the others; their browsers are told in real time)
/// - lockout after repeated wrong passwords
/// - same answer + similar timing for "unknown e-mail" and "wrong password" (no user enumeration)
/// - account state (inactive) is revealed only AFTER the password is proven
/// </summary>
public sealed class AuthService(
    IStaffAuthStore store,
    IDomainRegistry domains,
    IJwtTokenService jwt,
    IPasswordHasher<object> hasher,
    ISessionValidator sessions,
    IRealtimeNotifier realtime,
    LoginThrottle throttle,
    IOptions<JwtOptions> jwtOptions,
    ILogger<AuthService> logger) : IAuthService
{
    // Verified against when the user does not exist so response time doesn't reveal it.
    private static readonly Lazy<string> DummyHash = new(() => new PasswordHasher<object>().HashPassword(new object(), Guid.NewGuid().ToString()));

    private readonly int _warningSeconds = (int)Math.Round(jwtOptions.Value.WarningBeforeExpiryMinutes * 60);

    public async Task<AuthOutcome> LoginAsync(LoginRequest request, HttpContext http, CancellationToken ct)
    {
        var domain = request.Domain;
        if (!domains.IsEnabled(domain)) return new(ErrorCodes.DomainUnavailable);

        var login = request.Username.Trim().ToLowerInvariant();
        if (throttle.IsLocked(domain, login)) return new(ErrorCodes.AccountLocked);

        var lookup = await store.FindAsync(domain, login, ct);
        if (lookup.Status == LookupStatus.Error) return new(ErrorCodes.DbError);

        var staff = lookup.Staff;
        if (!PasswordMatches(staff?.PasswordHash, request.Password))
            return new(throttle.RegisterFailure(domain, login) ? ErrorCodes.AccountLocked : ErrorCodes.InvalidCredentials);

        // Password proven — now it's safe to reveal account state.
        switch (staff!.IsActive)
        {
            case null:
                // The sign-in query doesn't return IsActive: refuse rather than let inactive accounts in.
                logger.LogError("TNS_006 'sign-in' does not return IsActive — sign-in refused (fail closed) for domain {Domain}", domain);
                return new(ErrorCodes.AccountStatusUnknown);
            case false:
                return new(ErrorCodes.AccountInactive);
        }
        throttle.Reset(domain, login);

        var userId = staff.Email.Trim().ToLowerInvariant();
        var sessionId = Guid.NewGuid();
        var issued = jwt.Issue(new TokenSubject(userId, staff.Email, staff.Name, staff.Role, domain), sessionId);

        var started = await store.StartSessionAsync(domain, new SessionWrite(sessionId, userId, TokenHasher.Sha256Hex(issued.Token),
            issued.ExpiresAtUtc, ClientInfo.GetUserAgent(http), ClientInfo.GetIp(http)), ct);
        if (!started) return new(ErrorCodes.DbError);

        // TNS_007 has already ended this person's other sessions; tell those browsers now.
        // The new browser hasn't opened its WebSocket yet, so only the OLD connections are in the group.
        await realtime.SessionReplacedAsync(domain, userId);

        return new(ErrorCodes.Ok, ToSession(staff.Name, staff.Email, staff.Role, domain, issued.ExpiresAtUtc), issued);
    }

    public async Task<AuthOutcome> RefreshAsync(ClaimsPrincipal user, HttpContext http, CancellationToken ct)
    {
        var oldSid = user.GetSessionId();
        var userId = user.GetUserId();
        var domain = user.GetDomain();
        var currentToken = http.Request.Cookies[AuthCookies.AuthToken];
        if (oldSid is null || userId is null || !domains.IsEnabled(domain) || string.IsNullOrEmpty(currentToken))
            return new(ErrorCodes.SessionInvalid);

        var currentHash = TokenHasher.Sha256Hex(currentToken);
        var ua = ClientInfo.GetUserAgent(http);
        var ip = ClientInfo.GetIp(http);

        // Re-read the profile so a role/name change applies on refresh, and a removed/inactive account stops here.
        var lookup = await store.FindAsync(domain!, userId, ct);
        if (lookup.Status == LookupStatus.Error) return new(ErrorCodes.DbError);
        if (lookup.Staff is not { IsActive: true } staff)
        {
            await store.EndSessionAsync(domain!, oldSid.Value, currentHash, ua, ip, ct);
            sessions.MarkEnded([oldSid.Value], ErrorCodes.SessionRevoked);
            return new(ErrorCodes.SessionRevoked);
        }

        var newSid = Guid.NewGuid();
        var issued = jwt.Issue(new TokenSubject(userId, staff.Email, staff.Name, staff.Role, domain!), newSid);

        var rotated = await store.RotateSessionAsync(domain!, oldSid.Value, currentHash,
            new SessionWrite(newSid, userId, TokenHasher.Sha256Hex(issued.Token), issued.ExpiresAtUtc, ua, ip), ct);

        // Old session is finished either way (rotated, or it was already revoked/replaced/expired).
        sessions.MarkEnded([oldSid.Value], ErrorCodes.SessionInvalid);
        if (!rotated) return new(ErrorCodes.SessionInvalid);

        return new(ErrorCodes.Ok, ToSession(staff.Name, staff.Email, staff.Role, domain!, issued.ExpiresAtUtc), issued);
    }

    public async Task LogoutAsync(HttpContext http, CancellationToken ct)
    {
        var token = http.Request.Cookies[AuthCookies.AuthToken];
        if (string.IsNullOrEmpty(token)) return;

        // Signature must be valid (lifetime may have passed) — forged tokens revoke nothing.
        var principal = await jwt.ReadIgnoringLifetimeAsync(token);
        var sid = principal?.GetSessionId();
        var domain = principal?.GetDomain();
        if (sid is null || !domains.IsEnabled(domain)) return;

        try
        {
            await store.EndSessionAsync(domain!, sid.Value, TokenHasher.Sha256Hex(token), ClientInfo.GetUserAgent(http), ClientInfo.GetIp(http), ct);
        }
        catch (DataAccessException)
        {
            // Cookie is still cleared by the caller; the session expires on its own.
            logger.LogWarning("Logout could not end the session in the database");
        }

        sessions.MarkEnded([sid.Value], ErrorCodes.SessionEnded);
        await realtime.SessionEndedAsync([sid.Value], ErrorCodes.SessionEnded);
    }

    /// <summary>Current session from the (already DB-validated) token — no extra DB call.</summary>
    public SessionInfo? GetSession(ClaimsPrincipal user)
    {
        if (!long.TryParse(user.FindFirstValue("exp"), out var expUnix)) return null;
        return ToSession(user.FindFirstValue(AppClaims.Name) ?? "", user.FindFirstValue(AppClaims.Email) ?? "",
                         user.GetRole() ?? "", user.GetDomain() ?? "", DateTimeOffset.FromUnixTimeSeconds(expUnix).UtcDateTime);
    }

    /// <summary>Constant-ish time: a hash is always verified, even for unknown users.</summary>
    private bool PasswordMatches(string? storedHash, string password)
    {
        if (string.IsNullOrEmpty(storedHash))
        {
            hasher.VerifyHashedPassword(new object(), DummyHash.Value, password);
            return false;
        }
        try
        {
            return hasher.VerifyHashedPassword(new object(), storedHash, password) != PasswordVerificationResult.Failed;
        }
        catch (FormatException)
        {
            // Not an Identity hash (e.g. plain text typed into the table) → never accepted.
            logger.LogWarning("Stored password has an invalid hash format");
            hasher.VerifyHashedPassword(new object(), DummyHash.Value, password);
            return false;
        }
    }

    private SessionInfo ToSession(string name, string email, string role, string domain, DateTime expiresAt) =>
        new(name, email, role, domain, DateTime.SpecifyKind(expiresAt, DateTimeKind.Utc), _warningSeconds, Theme: null);
}
