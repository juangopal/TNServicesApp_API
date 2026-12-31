using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using TNServicesApp_API.Common.Security;

namespace TNServicesApp_API.Common.Auth;

/// <summary>
/// [20-12-2026] New. A sign-in belongs to ONE browser tab (owner's rule). A tab opened by typing the address, a bookmark,
/// "Open link in new tab" or a new window must sign in itself; only a DUPLICATED tab is let in (the browser copies the
/// tab's sessionStorage into the duplicate, never into a new tab).
/// How: at sign-in the API makes a random tab key, gives it ONLY to the tab that signed in (kept in its sessionStorage) and
/// seals the key's SHA-256 in the token (claim "tkh"). Every request must show the key: header X-Tab-Key, or ?tk= where
/// the browser makes the request itself (live socket, image, download). The shared HttpOnly cookie alone gets nowhere.
/// "Stay signed in" keeps the same key, so duplicated tabs keep working. The key alone is useless without the cookie.
/// [20-12-2026] Owner: several PEOPLE may be signed in in one browser, each in their own tab (the same person only once).
/// The key also names the tab's own sign-in cookie (Slot, AuthCookies.cs), so a tab only ever reaches its own account. It is
/// made when a sign-in STARTS (login, forgot password), so two tabs can be halfway through a sign-in at the same time. Sent in
/// a header on every change, it is also the CSRF proof: another website can neither read it nor send it.
/// </summary>
public static class TabKey
{
    public const string Header = "X-Tab-Key";
    public const string Query = "tk";
    public const string Claim = "tkh";
    private const string Item = "tns.tab";   // [20-12-2026] HttpContext.Items: the key of a sign-in that starts in this request

    /// <summary>A new key (shown once, to the tab that signed in) and its fingerprint for the token.</summary>
    public static (string Key, string Hash) New()
    {
        var key = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        return (key, TokenHasher.Sha256Hex(key));
    }

    /// <summary>The key this request shows: the header; ?tk= only for GET and the live socket (no header possible there).</summary>
    public static string? From(HttpRequest request)
    {
        var header = request.Headers[Header].ToString();
        if (header.Length > 0) return header;
        return HttpMethods.IsGet(request.Method) || request.Path.StartsWithSegments("/hubs") ? request.Query[Query].ToString() : null;
    }

    /// <summary>[20-12-2026] A new key for a sign-in that starts in this request (login, forgot password); see <see cref="Of"/>.</summary>
    public static string Start(HttpContext http) => (string)(http.Items[Item] = New().Key);

    /// <summary>[20-12-2026] The key of this request's sign-in: one that just started here, else the one the tab sends.</summary>
    public static string? Of(HttpContext http) => http.Items[Item] as string ?? From(http.Request);

    /// <summary>[20-12-2026] Names the tab's cookies (16 hex = 64 bits of the key's SHA-256; tells nothing about the key).
    /// null for a missing or malformed key (real keys are 43 characters).</summary>
    public static string? Slot(string? key) => key is { Length: > 0 and <= 64 } ? TokenHasher.Sha256Hex(key)[..16] : null;

    /// <summary>true = the request shows the key of the tab that owns this token (compared in constant time).</summary>
    public static bool Matches(ClaimsPrincipal user, string? key)
    {
        var expected = user.FindFirstValue(Claim);
        if (string.IsNullOrEmpty(expected) || string.IsNullOrEmpty(key) || key.Length > 64) return false;   // keys are 43 chars
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(TokenHasher.Sha256Hex(key)), Encoding.ASCII.GetBytes(expected));
    }
}
