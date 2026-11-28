using System.Text.Json;
using TNServicesApp_API.Common.Data;

namespace TNServicesApp_API.Common.Auth;

public enum LookupStatus { Found, NotFound, Error }

/// <summary>A staff login row. <see cref="IsActive"/> is null when the procedure doesn't return it.</summary>
public sealed record StaffRecord(string Email, string Name, string Role, string? PasswordHash, bool? IsActive);

public readonly record struct StaffLookup(LookupStatus Status, StaffRecord? Staff = null);

public sealed record SessionWrite(Guid SessionId, string UserId, string TokenHash, DateTime ExpiresAtUtc, string? UserAgent, string? IpAddress);

/// <summary>
/// Talks to the procedures that ALREADY exist in every domain database:
///   TNS_006_SP_Staff_Register        — 'sign-in'
///   TNS_007_SP_UserSessionMonitoring — 'login', 'refresh', 'logout', 'is-session-active'
/// Their JSON shapes are used exactly as they are (TNS_007 reads PascalCase keys with
/// case-sensitive JSON paths, so its inputs are dictionaries — the serializer never renames them).
/// Only SHA-256 hashes of tokens are sent; the raw token never reaches the database.
/// </summary>
public interface IStaffAuthStore
{
    Task<StaffLookup> FindAsync(string domain, string email, CancellationToken ct);

    Task<bool> StartSessionAsync(string domain, SessionWrite s, CancellationToken ct);
    Task<bool> RotateSessionAsync(string domain, Guid oldSessionId, string currentTokenHash, SessionWrite next, CancellationToken ct);
    Task EndSessionAsync(string domain, Guid sessionId, string tokenHash, string? userAgent, string? ip, CancellationToken ct);
    Task<bool?> IsSessionActiveAsync(string domain, Guid sessionId, CancellationToken ct);
}

public sealed class StaffAuthStore(IDataAccess db, ILogger<StaffAuthStore> logger) : IStaffAuthStore
{
    private const string StaffSp = "dbo.TNS_006_SP_Staff_Register";
    private const string SessionSp = "dbo.TNS_007_SP_UserSessionMonitoring";

    // ── staff ──────────────────────────────────────────────────────────

    public async Task<StaffLookup> FindAsync(string domain, string email, CancellationToken ct)
    {
        var raw = await db.ExecuteRawAsync(domain, StaffSp, "sign-in", new { username = email }, ct);
        if (raw.Json is null) return new(LookupStatus.Error);

        using var doc = Parse(raw.Json, "sign-in");
        if (doc is null) return new(LookupStatus.Error);

        // { data: {...}, message } on pass; { data: null, message } when not found; { message } on SQL error
        if (!doc.RootElement.TryGetProperty("data", out var data)) return new(LookupStatus.Error);
        if (data.ValueKind != JsonValueKind.Object) return new(LookupStatus.NotFound);

        var email2 = Str(data, "Email");
        if (string.IsNullOrEmpty(email2)) return new(LookupStatus.Error);

        return new(LookupStatus.Found, new StaffRecord(
            email2,
            Str(data, "Name") ?? string.Empty,
            Str(data, "Role") ?? string.Empty,
            Str(data, "Password"),
            Flag(data, "IsActive")));
    }

    // ── sessions ───────────────────────────────────────────────────────

    public async Task<bool> StartSessionAsync(string domain, SessionWrite s, CancellationToken ct)
    {
        var raw = await db.ExecuteRawAsync(domain, SessionSp, "login", new Dictionary<string, object?>
        {
            ["SessionId"] = s.SessionId,
            ["UserId"] = s.UserId,
            ["Token"] = s.TokenHash,
            ["ExpiresAt"] = s.ExpiresAtUtc,
            ["UserAgent"] = s.UserAgent,
            ["IpAddress"] = s.IpAddress,
            ["Domain"] = domain
        }, ct);
        return Ok(raw, "login");
    }

    public async Task<bool> RotateSessionAsync(string domain, Guid oldSessionId, string currentTokenHash, SessionWrite next, CancellationToken ct)
    {
        var raw = await db.ExecuteRawAsync(domain, SessionSp, "refresh", new Dictionary<string, object?>
        {
            ["SessionId"] = oldSessionId,
            ["NewSessionId"] = next.SessionId,
            ["CurrentToken"] = currentTokenHash,
            ["Token"] = next.TokenHash,
            ["ExpiresAt"] = next.ExpiresAtUtc,
            ["UserAgent"] = next.UserAgent,
            ["IpAddress"] = next.IpAddress,
            ["Domain"] = domain
        }, ct);
        return Ok(raw, "refresh", expectedFailure: true);   // a revoked/replaced session fails here by design
    }

    public async Task EndSessionAsync(string domain, Guid sessionId, string tokenHash, string? userAgent, string? ip, CancellationToken ct)
    {
        var raw = await db.ExecuteRawAsync(domain, SessionSp, "logout", new Dictionary<string, object?>
        {
            ["SessionId"] = sessionId,
            ["Token"] = tokenHash,
            ["UserAgent"] = userAgent,
            ["IpAddress"] = ip,
            ["Domain"] = domain
        }, ct);
        Ok(raw, "logout", expectedFailure: true);           // unknown session = already gone; logout stays idempotent
    }

    public async Task<bool?> IsSessionActiveAsync(string domain, Guid sessionId, CancellationToken ct)
    {
        var raw = await db.ExecuteRawAsync(domain, SessionSp, "is-session-active",
                                           new Dictionary<string, object?> { ["SessionId"] = sessionId }, ct);
        if (!raw.IsPass || raw.Json is null) return null;

        using var doc = Parse(raw.Json, "is-session-active");
        return doc is not null && doc.RootElement.TryGetProperty("data", out var d) ? Flag(d, "IsActive") : null;
    }

    // ── helpers ────────────────────────────────────────────────────────

    /// <summary>pass → true. fail → logs ONLY the SQL error number (never the message text).</summary>
    private bool Ok(SqlRawResult raw, string op, bool expectedFailure = false)
    {
        if (raw.IsPass) return true;
        if (!expectedFailure)
        {
            int? number = null;
            using var doc = raw.Json is null ? null : Parse(raw.Json, op);
            if (doc is not null && doc.RootElement.TryGetProperty("ErrorNumber", out var n) && n.TryGetInt32(out var v)) number = v;
            logger.LogWarning("TNS_007 {Op} failed (error {Number})", op, number);
        }
        return false;
    }

    private JsonDocument? Parse(string json, string op)
    {
        try { return JsonDocument.Parse(json); }
        catch (JsonException) { logger.LogError("Unreadable @OutJSON from {Op}", op); return null; }
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary>Accepts true/false or 1/0 (TINYINT columns serialise as numbers).</summary>
    private static bool? Flag(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v)) return null;
        return v.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number when v.TryGetInt32(out var i) => i != 0,
            _ => null
        };
    }
}
