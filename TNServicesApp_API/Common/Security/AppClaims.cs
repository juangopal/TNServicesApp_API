using System.Security.Claims;

namespace TNServicesApp_API.Common.Security;

/// <summary>Short JWT claim names (MapInboundClaims = false keeps them as-is).</summary>
public static class AppClaims
{
    /// <summary>[17-12-2026] dbo.Users.UserId (a number, unique within a domain DB). Was the e-mail of the old Staff_Profile.</summary>
    public const string UserId = "sub";
    public const string Email = "email";
    public const string Name = "name";
    public const string Role = "role";
    public const string Domain = "domain";
    public const string SessionId = "sid";

    public static string? GetUserId(this ClaimsPrincipal user) => user.FindFirstValue(UserId);

    /// <summary>[17-12-2026] The same id as a number, for the procedures (null = not a number: an old token).</summary>
    public static int? GetAccountId(this ClaimsPrincipal user) =>
        int.TryParse(user.FindFirstValue(UserId), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id) ? id : null;

    public static Guid? GetSessionId(this ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(SessionId), out var id) ? id : null;

    public static string? GetDomain(this ClaimsPrincipal user) => user.FindFirstValue(Domain);
    public static string? GetRole(this ClaimsPrincipal user) => user.FindFirstValue(Role);
}

/// <summary>
/// [17-12-2026] Role codes exactly as in dbo.Roles.Code (RoleId 1-5, [25-12-2026] + 6 GateOfficer; the token carries the code). Replaces the old
/// Staff_Profile list (SuperAdmin, Admin, Staff, Edu-Staff, Validator); Edu-Staff and Validator no longer exist.
/// </summary>
public static class Roles
{
    public const string Developer = "Developer";
    public const string SuperAdmin = "SuperAdmin";
    public const string Admin = "Admin";
    public const string Coordinator = "Coordinator";
    public const string Staff = "Staff";
    /// <summary>[25-12-2026] Change 032 (RoleId 6): checks students in at the ceremony gate (owner: "entrance gate security
    /// checking purpose"). Added by the Developer / Super Admin; sees the dashboard and the ceremony attendance list only.</summary>
    public const string GateOfficer = "GateOfficer";

    /// <summary>The roles that see service status (mail, storage). [18-12-2026] "who is online" moved to the User management page.</summary>
    public static readonly string[] Administrators = [Developer, SuperAdmin, Admin];
}

/// <summary>Logical domain codes (must match "Domains" in appsettings).</summary>
public static class DomainCodes
{
    public const string Education = "education";
    public const string Sports = "sports";
    public const string Medicine = "medicine";
}
