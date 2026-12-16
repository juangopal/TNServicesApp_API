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
/// Role names exactly as stored in Staff_Profile.Role. The domain databases have no Roles table, so this is the only list.
/// </summary>
public static class Roles
{
    public const string SuperAdmin = "SuperAdmin";
    public const string Admin = "Admin";
    public const string Staff = "Staff";
    public const string EduStaff = "Edu-Staff";
    public const string Validator = "Validator";

    public static readonly string[] Administrators = [SuperAdmin, Admin];
}

/// <summary>Logical domain codes (must match "Domains" in appsettings).</summary>
public static class DomainCodes
{
    public const string Education = "education";
    public const string Sports = "sports";
    public const string Medicine = "medicine";
}
