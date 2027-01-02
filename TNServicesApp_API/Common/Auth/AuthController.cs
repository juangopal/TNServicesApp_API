using System.Security.Claims;   // [02-01-2027] WithThemeAsync
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TNServicesApp_API.Common.Http;
using TNServicesApp_API.Common.Security;

namespace TNServicesApp_API.Common.Auth;

/// <summary>
/// The SINGLE login for every domain. The chosen domain travels in the body, picks
/// that domain's database, and is sealed into the token; domain controllers enforce it.
/// [20-12-2026] No CSRF cookie and no [IgnoreAntiforgeryToken] any more: a signed-in change needs the tab key header
/// (TabKey.cs); the public steps below carry only their own SameSite=Strict cookies and are rate limited.
/// </summary>
[Route("api/auth")]
public sealed class AuthController(IAuthService auth, IServiceProvider services) : ApiControllerBase   // [02-01-2027] + services (the theme)
{
    /// <summary>
    /// Sign in to a domain. Ends any other active session of the same person. [17-12-2026] Answers a SignInStep: "done"
    /// (signed in), "code" (a top role: enter the mailed code) or "password" (first sign-in: set an own password).
    /// </summary>
    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.Login)]
    public async Task<IActionResult> Login([FromBody] LoginRequest request, CancellationToken ct) =>
        await AnswerAsync(await auth.LoginAsync(request, HttpContext, ct), ct);

    /// <summary>[17-12-2026] The 6-digit code from the mail. The step itself travels in the HttpOnly step cookie.</summary>
    [HttpPost("code")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.Login)]
    public async Task<IActionResult> Code([FromBody] CodeRequest request, CancellationToken ct) =>
        await AnswerAsync(await auth.VerifyCodeAsync(request, HttpContext, ct), ct);

    /// <summary>[17-12-2026] A new code for the same step; the earlier code stops working.</summary>
    [HttpPost("code/resend")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.Login)]
    public async Task<IActionResult> ResendCode(CancellationToken ct) =>
        await AnswerAsync(await auth.ResendCodeAsync(HttpContext, ct), ct);

    /// <summary>[17-12-2026] The own password: first sign-in (then signed in) or forgot password (then "signin").</summary>
    [HttpPost("password")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.Login)]
    public async Task<IActionResult> Password([FromBody] NewPasswordRequest request, CancellationToken ct) =>
        await AnswerAsync(await auth.SetPasswordAsync(request, HttpContext, ct), ct);

    /// <summary>
    /// [20-12-2026] Profile: change my own password (the current one is needed). This tab stays signed in; the person's
    /// other sign-ins end at once. Signed in only, with the CSRF token (no IgnoreAntiforgeryToken here).
    /// </summary>
    [HttpPost("password/change")]
    [Authorize]
    [EnableRateLimiting(RateLimitPolicies.Login)]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request, CancellationToken ct)
    {
        var outcome = await auth.ChangePasswordAsync(request, User, HttpContext, ct);
        return outcome.Succeeded ? Success("Your password was changed. Any other device where you were signed in is signed out.")
                                 : Failure(outcome.Code, outcome.Message);
    }

    /// <summary>[17-12-2026] Forgot password: mails a code. The same answer whether the e-mail has an account or not.</summary>
    [HttpPost("forgot")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.Login)]
    public async Task<IActionResult> Forgot([FromBody] ForgotRequest request, CancellationToken ct) =>
        await AnswerAsync(await auth.ForgotAsync(request, HttpContext, ct), ct);

    /// <summary>
    /// [17-12-2026] "Back to sign in": ends this browser's unfinished step (code or new password), so nobody else at the
    /// same computer can carry it on. It only removes the step cookie; nothing else is touched.
    /// </summary>
    [HttpPost("cancel")]
    [AllowAnonymous]
    public IActionResult Cancel()
    {
        AuthCookies.ClearStep(HttpContext, TabKey.From(Request));   // [20-12-2026] this tab's step only (another tab may be signing in)
        return Success("Back to sign in.");
    }

    /// <summary>Current session (used on page reload). Does NOT extend the session.</summary>
    [HttpGet("session")]
    [Authorize]
    public async Task<IActionResult> Session(CancellationToken ct)   // [02-01-2027] async: + the person's theme
    {
        var info = auth.GetSession(User);
        if (info is null) return Failure(ErrorCodes.SessionInvalid);
        return Success(await WithThemeAsync(info, User, ct));   // [20-12-2026] no CSRF token to hand out any more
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
            // DB hiccup: keep the session, let the user retry. [20-12-2026] only this tab's cookie goes
            if (outcome.Code != ErrorCodes.DbError) AuthCookies.ClearAuth(HttpContext);
            return Failure(outcome.Code);
        }

        CompleteSignIn(outcome);
        return Success(outcome.Step!.Session!, "Session extended.");   // [17-12-2026] the session is inside the step now
    }

    /// <summary>
    /// Idempotent; clears the cookies. [16-12-2026] Exception: database unreachable → 503 and the cookie is kept, because
    /// it is needed to end the session row. The app stays signed out and retries until this succeeds.
    /// </summary>
    [HttpPost("logout")]
    [AllowAnonymous]
    public async Task<IActionResult> Logout()
    {
        var result = await auth.LogoutAsync(HttpContext);
        if (result == LogoutResult.Unavailable) return Failure(ErrorCodes.ServiceUnavailable);
        // [20-12-2026] only this tab's own cookie goes: the browser's other accounts stay signed in
        if (result == LogoutResult.Done) { AuthCookies.ClearAuth(HttpContext); AuthCookies.ClearLegacy(HttpContext); }
        return Success("Signed out successfully.");
    }

    /// <summary>[17-12-2026] One answer for every sign-in step; the cookies are set only when the person is signed in.</summary>
    private async Task<IActionResult> AnswerAsync(AuthOutcome outcome, CancellationToken ct)   // [02-01-2027] was Answer (sync): + the theme
    {
        if (!outcome.Succeeded) return Failure(outcome.Code, outcome.Message);
        // [20-12-2026] every step answer carries this sign-in's tab key (made when it started): the tab sends it with the next step
        var step = outcome.Step! with { TabKey = TabKey.Of(HttpContext) };
        if (outcome.Token is null) return Success(step);

        CompleteSignIn(outcome);
        // [02-01-2027] signed in: the person's own theme comes with this answer, so the first screen is painted in it
        if (step.Session is { } session) step = step with { Session = await WithThemeAsync(session, outcome.Token.Principal, ct) };
        return Success(step, "Signed in successfully.");
    }

    /// <summary>
    /// [02-01-2027] New (owner: "faster response on applying user's prefered theme"): the session answer with the person's own
    /// theme (the domain's ISessionThemeSource; none = the browser keeps the default). Only the page-load and signed-in answers
    /// carry it; "stay signed in" does not, so it can never undo a theme change that is still being saved.
    /// </summary>
    private async Task<SessionInfo> WithThemeAsync(SessionInfo session, ClaimsPrincipal who, CancellationToken ct) =>
        services.GetKeyedService<ISessionThemeSource>(session.Domain) is { } source && who.GetAccountId() is { } id
            ? session with { Theme = await source.ThemeAsync(id, ct) }
            : session;

    // [20-12-2026] the cookie is named after this sign-in's tab key (one per account); no CSRF cookie any more
    private void CompleteSignIn(AuthOutcome outcome)
    {
        AuthCookies.SetAuth(Response, TabKey.Of(HttpContext)!, outcome.Token!.Token, outcome.Token.ExpiresAtUtc);
        AuthCookies.ClearLegacy(HttpContext);
    }
}
