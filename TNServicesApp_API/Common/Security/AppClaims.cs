using System.Collections.Frozen;
using System.Security.Claims;

namespace TNServicesApp_API.Common.Security;

/// <summary>Short JWT claim names (MapInboundClaims = false keeps them as-is).</summary>
public static class AppClaims
{
    /// <summary>The staff member's login id = Staff_Profile.Email (lower-case), unique within a domain DB.</summary>
    public const string UserId = "sub";
    public const string Email = "email";
    public const string Name = "name";
    public const string Role = "role";
    public const string Domain = "domain";
    public const string SessionId = "sid";

    public static string? GetUserId(this ClaimsPrincipal user) => user.FindFirstValue(UserId);

    public static Guid? GetSessionId(this ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(SessionId), out var id) ? id : null;

    public static string? GetDomain(this ClaimsPrincipal user) => user.FindFirstValue(Domain);
    public static string? GetRole(this ClaimsPrincipal user) => user.FindFirstValue(Role);
}

/// <summary>
/// Role names exactly as stored in Staff_Profile.Role, with their RoleId and rank.
/// Rank stops privilege escalation: nobody can create a user with a rank equal to or above their own.
/// (The domain databases have no Roles table, so this is the single place roles are defined.)
/// </summary>
public static class Roles
{
    public const string SuperAdmin = "SuperAdmin";
    public const string Admin = "Admin";
    public const string Staff = "Staff";
    public const string EduStaff = "Edu-Staff";
    public const string Validator = "Validator";

    public static readonly string[] Administrators = [SuperAdmin, Admin];

    public sealed record RoleInfo(byte Id, string Name, int Rank);

    private static readonly FrozenDictionary<byte, RoleInfo> ById = new RoleInfo[]
    {
        new(0, SuperAdmin, 100),
        new(1, Admin, 80),
        new(2, Staff, 40),
        new(3, EduStaff, 40),
        new(4, Validator, 30),
    }.ToFrozenDictionary(r => r.Id);

    private static readonly FrozenDictionary<string, RoleInfo> ByName =
        ById.Values.ToFrozenDictionary(r => r.Name, StringComparer.OrdinalIgnoreCase);

    public static RoleInfo? Find(byte id) => ById.GetValueOrDefault(id);

    /// <summary>Rank of a role name; unknown roles get 0 (lowest).</summary>
    public static int RankOf(string? name) => name is not null && ByName.TryGetValue(name, out var r) ? r.Rank : 0;
}

/// <summary>Logical domain codes (must match "Domains" in appsettings).</summary>
public static class DomainCodes
{
    public const string Education = "education";
    public const string Sports = "sports";
    public const string Medicine = "medicine";
}
