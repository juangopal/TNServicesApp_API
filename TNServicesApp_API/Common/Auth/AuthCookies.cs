namespace TNServicesApp_API.Common.Auth;

/// <summary>
/// Cookie handling in one place. Every cookie is HttpOnly, Secure, SameSite=Strict: JS can never read it (XSS can't steal
/// it) and another website's request never carries it.
/// [20-12-2026] Owner: several people may be signed in in ONE browser, each in their own tab, but the same person only once
/// (the database ends a person's older sign-in). So each sign-in has its OWN cookie, named after its tab's key:
///   tns_a_{slot}    the sign-in token                    (was the one shared "auth_token")
///   tns_step_{slot} an unfinished sign-in step (code / own password), sent only to /api/auth   (was "tns_step")
/// A tab reaches only the cookie its key names. The CSRF cookies are gone: one shared cookie can't belong to several
/// people; the tab key, required in a header on every change, is the CSRF proof now (TabKey.cs).
/// </summary>
public static class AuthCookies
{
    public const string AuthPrefix = "tns_a_";
    private const string StepPrefix = "tns_step_";
    private const string StepPath = "/api/auth";

    /// <summary>
    /// [20-12-2026] Live accounts one browser may hold. Every request carries all their cookies (about 0.7 KB each): six
    /// keep it near 4 KB, well under the 8 KB a proxy allows for one header (nginx default). Enough for all five roles.
    /// </summary>
    public const int MaxSignIns = 6;

    // [20-12-2026] cookies of the one-sign-in-per-browser version; removed from a browser that still has them
    private static readonly (string Name, string Path)[] Legacy = [("auth_token", "/"), ("XSRF-TOKEN", "/"), ("tns.af", "/"), ("tns_step", StepPath)];

    /// <summary>
    /// 2026-11-28 (bug fix — auto-expired sessions stayed IsActive = 1): the cookie now outlives the JWT by this grace
    /// period. Previously the browser deleted the cookie at the exact expiry moment, so the SPA's sign-out call carried
    /// no token and the server could not end the session row. An EXPIRED token is useless for everything except logout:
    /// every [Authorize] endpoint (incl. refresh) validates lifetime with zero clock skew, while logout only verifies the
    /// signature (ReadIgnoringLifetimeAsync) to end that one session.
    /// </summary>
    private static readonly TimeSpan LogoutGrace = TimeSpan.FromMinutes(15);

    private static CookieOptions Options(string path) =>
        new() { HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, Path = path, IsEssential = true };

    // ── the sign-in token ──

    /// <summary>[20-12-2026] The name of a tab's sign-in cookie; null without a usable key.</summary>
    public static string? AuthName(string? tabKey) => TabKey.Slot(tabKey) is { } slot ? AuthPrefix + slot : null;

    /// <summary>[20-12-2026] The token of the tab whose key the request shows (header, or ?tk= where allowed).</summary>
    public static string? GetAuth(HttpRequest request) => AuthName(TabKey.From(request)) is { } name ? request.Cookies[name] : null;

    public static void SetAuth(HttpResponse response, string tabKey, string token, DateTime expiresAtUtc)
    {
        var options = Options("/");
        options.Expires = expiresAtUtc + LogoutGrace;   // 2026-11-28: was exactly expiresAtUtc (see LogoutGrace)
        response.Cookies.Append(AuthName(tabKey)!, token, options);
    }

    /// <summary>[20-12-2026] Removes THIS tab's sign-in cookie (if the browser sent it); the browser's other accounts keep theirs.</summary>
    public static void ClearAuth(HttpContext http)
    {
        if (AuthName(TabKey.From(http.Request)) is { } name && http.Request.Cookies.ContainsKey(name)) Remove(http.Response, name);
    }

    /// <summary>[20-12-2026] Every sign-in cookie the browser sent (name, token): one per account.</summary>
    public static IEnumerable<KeyValuePair<string, string>> AllAuth(HttpRequest request) =>
        request.Cookies.Where(c => c.Key.StartsWith(AuthPrefix, StringComparison.Ordinal));

    public static void Remove(HttpResponse response, string name) => response.Cookies.Delete(name, Options("/"));

    /// <summary>[20-12-2026] Removes the cookies of the earlier version, if the browser still has them.</summary>
    public static void ClearLegacy(HttpContext http)
    {
        foreach (var (name, path) in Legacy)
            if (http.Request.Cookies.ContainsKey(name)) http.Response.Cookies.Delete(name, Options(path));
    }

    // ── [17-12-2026] the sign-in step (code / own password) ──
    // Holds which person and which mail-code step the tab is in, encrypted and time-limited by the server (AuthService
    // protects it). HttpOnly + sent only to /api/auth: the page's JavaScript never sees the step id.

    private static string? StepName(string? tabKey) => TabKey.Slot(tabKey) is { } slot ? StepPrefix + slot : null;

    public static string? GetStep(HttpRequest request, string? tabKey) => StepName(tabKey) is { } name ? request.Cookies[name] : null;

    public static void SetStep(HttpResponse response, string tabKey, string protectedValue, TimeSpan lifetime)
    {
        var options = Options(StepPath);
        options.MaxAge = lifetime;
        response.Cookies.Append(StepName(tabKey)!, protectedValue, options);
    }

    /// <summary>[20-12-2026] Removes the tab's step cookie, only when the browser sent it (no needless Set-Cookie).</summary>
    public static void ClearStep(HttpContext http, string? tabKey)
    {
        if (StepName(tabKey) is { } name && http.Request.Cookies.ContainsKey(name)) http.Response.Cookies.Delete(name, Options(StepPath));
    }
}
