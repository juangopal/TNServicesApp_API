using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace TNServicesApp_API.Common.Security;

public static class ClientInfo
{
    private const int MaxUserAgent = 512;

    /// <summary>
    /// Client IP AFTER ForwardedHeaders middleware ran (which only trusts known
    /// proxies). Never reads X-Forwarded-For directly — that header is spoofable.
    /// </summary>
    public static string? GetIp(HttpContext? ctx)
    {
        var ip = ctx?.Connection.RemoteIpAddress;
        if (ip is null) return null;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        return ip.ToString();
    }

    /// <summary>
    /// [16-12-2026] For "n tries a minute per address". One IPv6 connection owns a whole range (/64), so the range counts as
    /// one address. Otherwise an attacker gets new tries simply by changing the last digits.
    /// </summary>
    public static string GetNetwork(HttpContext ctx) =>
        ctx.Connection.RemoteIpAddress is { AddressFamily: AddressFamily.InterNetworkV6, IsIPv4MappedToIPv6: false } ip
            ? Convert.ToHexString(ip.GetAddressBytes(), 0, 8)
            : GetIp(ctx) ?? "?";

    public static string? GetUserAgent(HttpContext? ctx)
    {
        var ua = ctx?.Request.Headers.UserAgent.ToString();
        if (string.IsNullOrWhiteSpace(ua)) return null;
        ua = ua.Trim();
        return ua.Length <= MaxUserAgent ? ua : ua[..MaxUserAgent];
    }

    // [16-12-2026] Order matters: Edge and Opera also say "Chrome", Chrome also says "Safari", Android also says "Linux".
    private static readonly (string Mark, string Name)[] Browsers =
        [("Edg", "Edge"), ("OPR", "Opera"), ("Firefox", "Firefox"), ("FxiOS", "Firefox"), ("Chrome", "Chrome"), ("CriOS", "Chrome"), ("Safari", "Safari")];
    private static readonly (string Mark, string Name)[] Systems =
        [("Windows", "Windows"), ("Android", "Android"), ("iPhone", "iPhone"), ("iPad", "iPad"), ("Macintosh", "Mac"), ("Linux", "Linux")];

    /// <summary>[16-12-2026] For people, e.g. "Chrome on Windows". Only our own words: the header itself can contain anything.</summary>
    public static string DescribeDevice(HttpContext? ctx)
    {
        var ua = GetUserAgent(ctx) ?? "";
        return $"{Find(Browsers) ?? "Unknown browser"} on {Find(Systems) ?? "unknown device"}";

        string? Find((string Mark, string Name)[] list) => Array.Find(list, x => ua.Contains(x.Mark, StringComparison.Ordinal)).Name;
    }
}

public static class TokenHasher
{
    /// <summary>SHA-256 (hex) of a token — the DB stores only this, never the token.</summary>
    public static string Sha256Hex(string token)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes(token), hash);
        return Convert.ToHexString(hash);
    }
}
