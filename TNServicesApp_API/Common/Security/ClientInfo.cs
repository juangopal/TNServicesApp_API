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

    public static string? GetUserAgent(HttpContext? ctx)
    {
        var ua = ctx?.Request.Headers.UserAgent.ToString();
        if (string.IsNullOrWhiteSpace(ua)) return null;
        ua = ua.Trim();
        return ua.Length <= MaxUserAgent ? ua : ua[..MaxUserAgent];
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
