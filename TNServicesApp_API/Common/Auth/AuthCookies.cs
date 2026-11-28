using Microsoft.AspNetCore.Antiforgery;

namespace TNServicesApp_API.Common.Auth;

/// <summary>
/// Cookie handling in one place.
/// - auth_token : HttpOnly, Secure, SameSite=Strict  (JS can never read it → XSS can't steal it)
/// - XSRF-TOKEN : readable by JS, echoed back in the X-XSRF-TOKEN header (double-submit CSRF defence)
/// </summary>
public static class AuthCookies
{
    public const string AuthToken = "auth_token";
    public const string XsrfRequestToken = "XSRF-TOKEN";
    public const string XsrfHeader = "X-XSRF-TOKEN";
    public const string AntiforgeryCookie = "tns.af";

    /// <summary>
    /// 2026-11-28 (bug fix — auto-expired sessions stayed IsActive = 1): the cookie now outlives the JWT by this grace
    /// period. Previously the browser deleted the cookie at the exact expiry moment, so the SPA's sign-out call carried
    /// no token and the server could not end the session row. An EXPIRED token is useless for everything except logout:
    /// every [Authorize] endpoint (incl. refresh) validates lifetime with zero clock skew, while logout only verifies the
    /// signature (ReadIgnoringLifetimeAsync) to end that one session.
    /// </summary>
    private static readonly TimeSpan LogoutGrace = TimeSpan.FromMinutes(15);

    public static void SetAuth(HttpResponse response, string token, DateTime expiresAtUtc) =>
        response.Cookies.Append(AuthToken, token, new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Strict,
            Path = "/",
            Expires = expiresAtUtc + LogoutGrace,   // 2026-11-28: was exactly expiresAtUtc (see LogoutGrace)
            IsEssential = true
        });

    /// <summary>Issues a fresh CSRF token pair bound to <see cref="HttpContext.User"/>.</summary>
    public static void IssueAntiforgery(HttpContext context, IAntiforgery antiforgery)
    {
        var tokens = antiforgery.GetAndStoreTokens(context);
        if (tokens.RequestToken is null) return;

        context.Response.Cookies.Append(XsrfRequestToken, tokens.RequestToken, new CookieOptions
        {
            HttpOnly = false,          // the SPA must read it
            Secure = true,
            SameSite = SameSiteMode.Strict,
            Path = "/",
            IsEssential = true
        });
    }

    public static void ClearAll(HttpResponse response)
    {
        var strict = new CookieOptions { Path = "/", Secure = true, SameSite = SameSiteMode.Strict };
        response.Cookies.Delete(AuthToken, strict);
        response.Cookies.Delete(XsrfRequestToken, strict);
        response.Cookies.Delete(AntiforgeryCookie, strict);
    }
}
