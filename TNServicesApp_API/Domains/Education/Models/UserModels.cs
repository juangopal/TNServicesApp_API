using System.ComponentModel.DataAnnotations;
using TNServicesApp_API.Common.Security;   // [22-12-2026] [Aadhaar]

namespace TNServicesApp_API.Domains.Education.Models;

/// <summary>
/// [22-12-2026] New (change 023). The details every staff account must have (owner: Aadhaar "as mandatory one", and the
/// address with area, city, district, state and pincode "for future data analytics"); given by the manager (User management)
/// or by the person (Profile). The state comes from the district. Checked again in TNS_SP_Users.
/// </summary>
public abstract class StaffDetailsRequest
{
    /// <summary>12 digits (spaces allowed). Needed for a new account and for an older one that has none; leave it out to keep the saved one.</summary>
    [Aadhaar] public string? Aadhaar { get; init; }
    /// <summary>[25-12-2026] change 033 (owner: "Also add the gender data to the roles user ... mandate them while updating the
    /// profile"): dbo.Gender (1 Male, 2 Female, 4 Others), needed at every save, so an older account gives it at its next one.</summary>
    [Range(1, byte.MaxValue, ErrorMessage = "Choose the gender.")] public byte GenderId { get; init; }
    [Required(ErrorMessage = "Enter the address (door number and street)."), StringLength(300, MinimumLength = 5, ErrorMessage = "The address must have 5 to 300 letters.")]
    public string Address { get; init; } = string.Empty;
    [Required(ErrorMessage = "Enter the area."), StringLength(100, MinimumLength = 2, ErrorMessage = "The area must have 2 to 100 letters.")]
    public string Area { get; init; } = string.Empty;
    [Required(ErrorMessage = "Enter the city or town."), StringLength(100, MinimumLength = 2, ErrorMessage = "The city must have 2 to 100 letters.")]
    public string City { get; init; } = string.Empty;
    [Range(1, short.MaxValue, ErrorMessage = "Choose the district.")] public short DistrictId { get; init; }
    [Required(ErrorMessage = "Enter the pincode."), RegularExpression("^[1-9][0-9]{5}$", ErrorMessage = "Enter a valid 6-digit pincode.")]
    public string Pincode { get; init; } = string.Empty;
    /// <summary>[24-12-2026] change 031: a photo or PDF of the Aadhaar card (ProofRules). Needed with a new account, a new number,
    /// and once for an account without one; leave it out to keep the saved one. TNS_SP_Users decides.</summary>
    public IFormFile? AadhaarProof { get; init; }
}

/// <summary>
/// [18-12-2026] New. Add or change a person (User management). The same rules are checked again in TNS_SP_Users, which also
/// decides whether the signed-in person may give this role and area.
/// </summary>
public sealed class UserSaveRequest : StaffDetailsRequest   // [22-12-2026] + Aadhaar and address
{
    [Range(2, 6, ErrorMessage = "Choose the role.")] public byte RoleId { get; init; }   // [25-12-2026] + 6 Gate Officer (change 032)
    [Required(ErrorMessage = "Enter the name."), StringLength(100, MinimumLength = 2, ErrorMessage = "The name must have 2 to 100 letters.")]
    public string Name { get; init; } = string.Empty;
    [Required(ErrorMessage = "Enter the e-mail address."), EmailAddress(ErrorMessage = "Enter a valid e-mail address."),
     StringLength(100, ErrorMessage = "The e-mail address is too long.")]
    public string Email { get; init; } = string.Empty;
    [Required(ErrorMessage = "Enter the mobile number."), RegularExpression("^[6-9][0-9]{9}$", ErrorMessage = "Enter a valid 10-digit mobile number.")]
    public string Phone { get; init; } = string.Empty;
    /// <summary>Coordinator only.</summary>
    [Range(1, short.MaxValue, ErrorMessage = "Choose the constituency.")] public short? ConstituencyId { get; init; }
    /// <summary>Staff only.</summary>
    [Range(1, int.MaxValue, ErrorMessage = "Choose the school.")] public int? SchoolId { get; init; }
    /// <summary>Change only: the version that was opened (from GET), so a newer save by someone else is not overwritten.</summary>
    [StringLength(20)] public string? RowVer { get; init; }
    /// <summary>[20-12-2026] The person's photo, 512 x 512 JPEG (stored in Zoho). Required for a new account; a change may leave it out.</summary>
    public IFormFile? Photo { get; init; }
    /// <summary>[20-12-2026] The same photo at 128 x 128 (kept in the database for lists). Comes with Photo.</summary>
    public IFormFile? PhotoSmall { get; init; }
}

/// <summary>[20-12-2026] New. Profile: my own name and mobile. The e-mail is changed only by the person above me.
/// [24-12-2026] change 031: now a form (it may carry the Aadhaar proof).</summary>
public sealed class MeUpdateRequest : StaffDetailsRequest   // [22-12-2026] + Aadhaar and address (owner: managers AND the person)
{
    [Required(ErrorMessage = "Enter your name."), StringLength(100, MinimumLength = 2, ErrorMessage = "The name must have 2 to 100 letters.")]
    public string Name { get; init; } = string.Empty;
    [Required(ErrorMessage = "Enter your mobile number."), RegularExpression("^[6-9][0-9]{9}$", ErrorMessage = "Enter a valid 10-digit mobile number.")]
    public string Phone { get; init; } = string.Empty;
    /// <summary>The version that was opened (from GET me), so two open tabs can't overwrite each other.</summary>
    [Required, StringLength(20)] public string RowVer { get; init; } = string.Empty;
}

/// <summary>[20-12-2026] New. Profile: my own photo (the same two sizes as <see cref="UserSaveRequest"/>).</summary>
public sealed class PhotoRequest
{
    public IFormFile? Photo { get; init; }
    public IFormFile? PhotoSmall { get; init; }
}

/// <summary>[02-01-2027] Change 058: my light / dark theme, kept with my account (dbo.UserPreferences), never in the browser.</summary>
public sealed class MeThemeRequest
{
    [Required(ErrorMessage = "Please choose a theme."), RegularExpression("^(light|dark|system)$", ErrorMessage = "Please choose light, dark or the device's setting.")]
    public string Theme { get; init; } = string.Empty;
}

/// <summary>[18-12-2026] New. Switch a person on or off; switching off needs a reason (shown to them at their next sign-in).</summary>
public sealed class UserActiveRequest
{
    public bool IsActive { get; init; }
    [StringLength(200, ErrorMessage = "The reason is too long (200 letters at most).")] public string? Reason { get; init; }
}
