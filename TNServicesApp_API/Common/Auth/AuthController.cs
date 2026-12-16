using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TNServicesApp_API.Common.Http;
using TNServicesApp_API.Common.Security;

namespace TNServicesApp_API.Common.Auth;

/// <summary>
/// The SINGLE login for every domain. The chosen domain travels in the body, picks
/// that domain's database, and is sealed into the token; domain controllers enforce it.
/// </summary>
[Route("api/auth")]
public sealed class AuthController(IAuthService auth, IAntiforgery antiforgery) : ApiControllerBase
{
    /// <summary>Sign in to a domain. Ends any other active session of the same staff member.</summary>
    [HttpPost("login")]
    [AllowAnonymous]
    [IgnoreAntiforgeryToken]          // no session exists yet; SameSite=Strict + rate limit protect it
    [EnableRateLimiting(RateLimitPolicies.Login)]
    public async Task<IActionResult> Login([FromBody] LoginRequest request, CancellationToken ct)
    {
        var outcome = await auth.LoginAsync(request, HttpContext, ct);
        if (!outcome.Succeeded) return Failure(outcome.Code);

        CompleteSignIn(outcome);
        return Success(outcome.Session!, "Signed in successfully.");
    }

    /// <summary>Current session (used on page reload). Does NOT extend the session.</summary>
    [HttpGet("session")]
    [Authorize]
    public IActionResult Session()
    {
        var info = auth.GetSession(User);
        if (info is null) return Failure(ErrorCodes.SessionInvalid);

        AuthCookies.IssueAntiforgery(HttpContext, antiforgery);
        return Success(info);
    }

    /// <summary>"Stay signed in": rotates the session and token.</summary>
    [HttpPost("refresh")]
    [Authorize]
    [EnableRateLimiting(RateLimitPolicies.Login)]
    public async Task<IActionResult> Refresh(CancellationToken ct)
    {
        var outcome = await auth.RefreshAsync(User, HttpContext, ct);
        if (!outcome.Succeeded)
        {
            if (outcome.Code != ErrorCodes.DbError) AuthCookies.ClearAll(Response);   // DB hiccup: keep the session, let the user retry
            return Failure(outcome.Code);
        }

        CompleteSignIn(outcome);
        return Success(outcome.Session!, "Session extended.");
    }

    /// <summary>
    /// Idempotent; clears the cookies. [16-12-2026] Exception: database unreachable → 503 and the cookie is kept, because
    /// it is needed to end the session row. The app stays signed out and retries until this succeeds.
    /// </summary>
    [HttpPost("logout")]
    [AllowAnonymous]
    [IgnoreAntiforgeryToken]          // must work even if the CSRF cookie is gone; it only ends the caller's own session
    public async Task<IActionResult> Logout()
    {
        if (!await auth.LogoutAsync(HttpContext)) return Failure(ErrorCodes.ServiceUnavailable);
        AuthCookies.ClearAll(Response);
        return Success("Signed out successfully.");
    }

    private void CompleteSignIn(AuthOutcome outcome)
    {
        AuthCookies.SetAuth(Response, outcome.Token!.Token, outcome.Token.ExpiresAtUtc);
        HttpContext.User = outcome.Token.Principal;     // bind the CSRF token to the new identity
        AuthCookies.IssueAntiforgery(HttpContext, antiforgery);
    }
}
