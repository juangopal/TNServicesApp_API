using System.ComponentModel.DataAnnotations;

namespace TNServicesApp_API.Domains.Education.Models;

// [20-12-2026] New (change 021). Registration: constituencies, schools and students. The same rules are checked again in the
// procedures (TNS_SP_Lists, TNS_SP_Schools, TNS_SP_Students), which also decide who may do what and in which area. Messages here are the ones the
// form shows under the field; keep them in step with the app's forms.

/// <summary>Add or change a constituency (Developer and Super Admin). The state never changes once added.</summary>
public sealed class ConstituencySaveRequest
{
    [Range(1, byte.MaxValue, ErrorMessage = "Choose the state.")] public byte StateId { get; init; }
    [Range(1, 999, ErrorMessage = "Enter the constituency number (1 to 999).")] public short Number { get; init; }
    [Required(ErrorMessage = "Enter the name."), StringLength(80, MinimumLength = 2, ErrorMessage = "The name must have 2 to 80 letters.")]
    public string Name { get; init; } = string.Empty;
    [Range(1, short.MaxValue, ErrorMessage = "Choose the district.")] public short DistrictId { get; init; }
    public bool IsActive { get; init; } = true;
}

/// <summary>Add or change a school (Developer, Super Admin, Admin). Change: with the version that was opened.</summary>
public sealed class SchoolSaveRequest
{
    [Required(ErrorMessage = "Enter the school name."), StringLength(150, MinimumLength = 3, ErrorMessage = "The name must have 3 to 150 letters.")]
    public string Name { get; init; } = string.Empty;
    [Required(ErrorMessage = "Enter the address."), StringLength(300, MinimumLength = 5, ErrorMessage = "The address must have 5 to 300 letters.")]
    public string Address { get; init; } = string.Empty;
    [Required(ErrorMessage = "Enter the pincode."), RegularExpression("^[1-9][0-9]{5}$", ErrorMessage = "Enter a valid 6-digit pincode.")]
    public string Pincode { get; init; } = string.Empty;
    [Range(1, short.MaxValue, ErrorMessage = "Choose the constituency.")] public short ConstituencyId { get; init; }
    [Range(1, byte.MaxValue, ErrorMessage = "Choose the school type.")] public byte SchoolTypeId { get; init; }
    public bool Has10th { get; init; }
    public bool Has12th { get; init; }
    [StringLength(20)] public string? RowVer { get; init; }
}

/// <summary>Switch a school on or off (a switched-off school can't get new students).</summary>
public sealed class SchoolActiveRequest
{
    public bool IsActive { get; init; }
}

/// <summary>One subject's mark (0-100). The subject codes come from the lists (subjects10 / subjects12).</summary>
public sealed class MarkEntry
{
    [Range(1, 255)] public byte Code { get; init; }
    [Range(0, 100, ErrorMessage = "Each mark must be from 0 to 100.")] public byte Mark { get; init; }
}

/// <summary>
/// Register or correct a student (every role, in their own area). A form, because the photo and the mark sheet come with it:
/// a new student needs both; a correction may leave them out (the stored ones stay).
/// </summary>
public sealed class StudentSaveRequest
{
    [Range(1, int.MaxValue, ErrorMessage = "Choose the school.")] public int SchoolId { get; init; }
    [Range(10, 12, ErrorMessage = "Choose 10th or 12th.")] public byte Standard { get; init; }
    [Required(ErrorMessage = "Enter the register number."), RegularExpression("^[0-9]{4,12}$", ErrorMessage = "The register number has 4 to 12 digits.")]
    public string RegisterNo { get; init; } = string.Empty;
    [Required(ErrorMessage = "Enter the student's name."), StringLength(100, MinimumLength = 2, ErrorMessage = "The name must have 2 to 100 letters.")]
    public string Name { get; init; } = string.Empty;
    public DateOnly DateOfBirth { get; init; }
    [Range(1, byte.MaxValue, ErrorMessage = "Choose the gender.")] public byte GenderId { get; init; }
    [Range(1, byte.MaxValue, ErrorMessage = "Choose the medium.")] public byte MediumId { get; init; }
    /// <summary>12th only: the group.</summary>
    [Range(1, byte.MaxValue, ErrorMessage = "Choose the group.")] public byte? GroupId { get; init; }
    /// <summary>10th: 5 subjects; 12th: 6 subjects.</summary>
    [Required, MinLength(5, ErrorMessage = "Enter the marks of every subject."), MaxLength(6)]
    public List<MarkEntry> Marks { get; init; } = [];
    [Required(ErrorMessage = "Enter the home address."), StringLength(300, MinimumLength = 5, ErrorMessage = "The address must have 5 to 300 letters.")]
    public string HomeAddress { get; init; } = string.Empty;
    [Required(ErrorMessage = "Enter the pincode."), RegularExpression("^[1-9][0-9]{5}$", ErrorMessage = "Enter a valid 6-digit pincode.")]
    public string HomePincode { get; init; } = string.Empty;
    [Range(1, short.MaxValue, ErrorMessage = "Choose the home constituency.")] public short HomeConstituencyId { get; init; }
    // [22-12-2026] change 023: area + city (the district and state come from the home constituency) and the Aadhaar number
    [Required(ErrorMessage = "Enter the area."), StringLength(100, MinimumLength = 2, ErrorMessage = "The area must have 2 to 100 letters.")]
    public string HomeArea { get; init; } = string.Empty;
    [Required(ErrorMessage = "Enter the city or town."), StringLength(100, MinimumLength = 2, ErrorMessage = "The city must have 2 to 100 letters.")]
    public string HomeCity { get; init; } = string.Empty;
    /// <summary>The student's Aadhaar number, 12 digits. Needed for a new student and for an older one that has none; leave it out to keep the saved one.</summary>
    [TNServicesApp_API.Common.Security.Aadhaar] public string? Aadhaar { get; init; }
    [Required(ErrorMessage = "Enter the parent's or guardian's name."), StringLength(100, MinimumLength = 2, ErrorMessage = "The name must have 2 to 100 letters.")]
    public string ParentName { get; init; } = string.Empty;
    [Range(1, byte.MaxValue, ErrorMessage = "Choose the relation.")] public byte ParentRelationId { get; init; }
    [Required(ErrorMessage = "Enter the mobile number."), RegularExpression("^[6-9][0-9]{9}$", ErrorMessage = "Enter a valid 10-digit mobile number.")]
    public string ParentPhone { get; init; } = string.Empty;
    /// <summary>The parent agreed that these details and files are kept for the ceremony.</summary>
    public bool Consent { get; init; }
    [StringLength(20)] public string? RowVer { get; init; }
    /// <summary>512 x 512 JPEG (stored in Zoho) and its 128 x 128 copy (kept in the database), as for people's photos.</summary>
    public IFormFile? Photo { get; init; }
    public IFormFile? PhotoSmall { get; init; }
    /// <summary>The mark sheet: a PDF of at most 2 MB (PdfRules).</summary>
    public IFormFile? MarkSheet { get; init; }
    /// <summary>[01-01-2027] Change 056: the student's Aadhaar card, a photo or PDF of at most 2 MB (ProofRules), encrypted before it
    /// leaves this server. Needed for a new student and for one without a saved proof (TNS_SP_Students AADHAAR_PROOF_REQUIRED).</summary>
    public IFormFile? AadhaarProof { get; init; }
    /// <summary>[01-01-2027] Change 056: an approver confirms the home address matches the Aadhaar proof (needed when the save leaves the
    /// student approved and it is new, never checked, or its address or proof changes: ADDRESS_CHECK_NEEDED).</summary>
    public bool AddressChecked { get; init; }
}

// [21-12-2026] change 022: the Subjects page (TNS_SP_Subjects) and the Settings page (TNS_SP_Lists). Rules again in SQL.

/// <summary>Add (no OldCode) or change a subject. Kind: 1 language, 2 main (set by the board: name only), 3 group subject (12th).</summary>
public sealed class SubjectSaveRequest
{
    [Range(10, 12, ErrorMessage = "Choose the standard.")] public byte Standard { get; init; }
    [Range(100, 255, ErrorMessage = "Enter the code (10th 100-199, 12th 200-255).")] public int Code { get; init; }
    public int? OldCode { get; init; }
    [Required(ErrorMessage = "Enter the name."), StringLength(35, MinimumLength = 2, ErrorMessage = "The name must have 2 to 35 letters."),
     RegularExpression(@"^[A-Za-z0-9 .&()/-]+$", ErrorMessage = "Use English letters, numbers and . & ( ) / - only.")]
    public string Name { get; init; } = string.Empty;
    [Range(1, 3, ErrorMessage = "Choose the kind.")] public byte Kind { get; init; }
    public bool IsActive { get; init; } = true;
}

/// <summary>Add (no GroupId) or change a 12th group: a name + exactly 4 group subjects (none = any 4 group subjects).</summary>
public sealed class GroupSaveRequest
{
    public int? GroupId { get; init; }
    [Required(ErrorMessage = "Enter the name."), StringLength(35, MinimumLength = 2, ErrorMessage = "The name must have 2 to 35 letters."),
     RegularExpression(@"^[A-Za-z0-9 .&()/-]+$", ErrorMessage = "Use English letters, numbers and . & ( ) / - only.")]
    public string Name { get; init; } = string.Empty;
    [MaxLength(4, ErrorMessage = "A group has 4 subjects.")] public int[] Subjects { get; init; } = [];
}

/// <summary>Add (no EventId) or change a ceremony (Developer, Super Admin). One is always the current one.
/// [26-12-2026] Change 046: IsCurrent removed: a new ceremony is Not started, and only Start (CeremonyStatusRequest, with a mailed
/// code) makes one current (an older app that still sends isCurrent is not refused: the value is not read).</summary>
public sealed class CeremonySaveRequest
{
    public int? EventId { get; init; }
    [Range(2020, 2100, ErrorMessage = "Enter the year (2020 to 2100).")] public short Year { get; init; }
    [Required(ErrorMessage = "Enter the title."), StringLength(120, MinimumLength = 3, ErrorMessage = "The title must have 3 to 120 letters.")]
    public string Title { get; init; } = string.Empty;
    public bool RegistrationOpen { get; init; }
    // [24-12-2026] change 027: how results are worked out, chosen when a ceremony is ADDED (later only with a code: rules)
    [Range(1, 2, ErrorMessage = "Choose how results are worked out.")] public byte RankingOption { get; init; } = 1;
    // [01-01-2027] change 055: when and where (left out = the saved values stay; TNS_SP_Lists checks them again)
    public CeremonyDetailsRequest? Details { get; init; }
}

/// <summary>[01-01-2027] Change 055 (owner: "through developer, SA we can add those details once the venue is confirmed"): the
/// ceremony's date, reporting time and venue. Each may stay empty until it is known; all four are needed before invitations are
/// confirmed, and while they are (TNS_SP_Lists: CEREMONY_DETAILS_NEEDED); the date is never in the past (CEREMONY_DATE_PAST).</summary>
public sealed class CeremonyDetailsRequest
{
    public DateOnly? CeremonyDate { get; init; }
    public TimeOnly? ReportingTime { get; init; }
    [StringLength(150, MinimumLength = 3, ErrorMessage = "The venue name must have 3 to 150 letters.")] public string? VenueName { get; init; }
    [StringLength(300, MinimumLength = 5, ErrorMessage = "The venue address must have 5 to 300 letters.")] public string? VenueAddress { get; init; }
}

/// <summary>[24-12-2026] Change 027: a ceremony's rules (results by + invitations) asked for: the code step.</summary>
public class CeremonyRulesRequest
{
    [Range(1, 2, ErrorMessage = "Choose how results are worked out.")] public byte RankingOption { get; init; }
    public bool InvitationsAllowed { get; init; }
    /// <summary>[24-12-2026] Change 029: the most family members who may come with one Selected student (left out = kept).</summary>
    [Range(1, 10, ErrorMessage = "Choose 1 to 10 family members.")] public byte? MaxFamily { get; init; }
    /// <summary>[25-12-2026] Change 034: the Confirm invitations rule (left out = kept; sent only with MaxFamily, the code's intent
    /// names the limit first). On closes registration and student changes (the rank list is final).</summary>
    public bool? ConfirmationsAllowed { get; init; }
    /// <summary>[25-12-2026] Change 038 (owner: "set the max limit through settings page for staff attendance from each school ... 2
    /// as default"): the most staff of one Selected school (left out = kept; sent only with ConfirmationsAllowed, the code's intent
    /// names that rule first). The school's Staff login counts when ticked.</summary>
    [Range(1, 10, ErrorMessage = "Choose 1 to 10 staff members.")] public byte? MaxStaff { get; init; }
    /// <summary>[26-12-2026] Change 045 (owner: "through settings we must configure the option to be allowed through toggle switch. If
    /// the switch is off then nothing should be updated in the ceremony attendance page"): the gate check-in rule (left out = kept;
    /// sent only with MaxStaff, the code's intent names the limit first). Off = the Ceremony attendance page only looks.</summary>
    public bool? AttendanceAllowed { get; init; }
}

/// <summary>[24-12-2026] Change 027: the same rules with the mailed code that confirms them.</summary>
public sealed class CeremonyRulesSaveRequest : CeremonyRulesRequest
{
    [Required(ErrorMessage = "Please ask for a code first.")] public Guid? ChallengeId { get; init; }
    [Required(ErrorMessage = "Enter the 6-digit code."), RegularExpression(@"^\d{6}$", ErrorMessage = "Enter the 6-digit code.")]
    public string Code { get; init; } = string.Empty;
}

/// <summary>[26-12-2026] Change 046 (owner: "The start and closed status will be updated or changed through developer and SA role
/// only"): the status a ceremony is to get, the code step. 2 = Live (Start a Not started one, or Reopen the closed current one),
/// 3 = Closed (every page only looks). TNS_SP_Lists event-status checks the move itself.</summary>
public class CeremonyStatusRequest
{
    [Range(2, 3, ErrorMessage = "Choose to start or to close the ceremony.")] public byte Status { get; init; }
}

/// <summary>[26-12-2026] Change 046: the same change with the mailed code that confirms it.</summary>
public sealed class CeremonyStatusSaveRequest : CeremonyStatusRequest
{
    [Required(ErrorMessage = "Please ask for a code first.")] public Guid? ChallengeId { get; init; }
    [Required(ErrorMessage = "Enter the 6-digit code."), RegularExpression(@"^\d{6}$", ErrorMessage = "Enter the 6-digit code.")]
    public string Code { get; init; } = string.Empty;
}

/// <summary>[02-01-2027] Change 059 (owner point 5): delete a closed ceremony's personal data: the mailed code and the signed
/// approval letter from the higher authority (a PDF, checked by PdfRules, stored encrypted).</summary>
public sealed class CeremonyDataDeleteRequest
{
    [Required(ErrorMessage = "Please ask for a code first.")] public Guid? ChallengeId { get; init; }
    [Required(ErrorMessage = "Enter the 6-digit code."), RegularExpression(@"^\d{6}$", ErrorMessage = "Enter the 6-digit code.")]
    public string Code { get; init; } = string.Empty;
    public IFormFile? Letter { get; init; }
}

/// <summary>[27-12-2026] Change 052 (owner: "Aim is to control the each roles count to max through settings page ... This configuration will be controlled by Developer account only"): the most switched-on accounts per role (Settings > Accounts
/// per role). 0 = no limit (Admins, Gate Officers only). TNS_SP_Lists checks the same ranges again and never goes below the accounts
/// switched on now (ROLE_LIMIT_BELOW). The Developer (one) and the Staff login (one per school) are fixed: not here.</summary>
public class RoleLimitsRequest
{
    [Required(ErrorMessage = "Choose how many Super Admins."), Range(1, 10, ErrorMessage = "Super Admins: choose 1 to 10.")]
    public int? SuperAdmins { get; init; }
    [Required(ErrorMessage = "Choose how many Admins."), Range(0, 999, ErrorMessage = "Admins: choose 1 to 999, or no limit.")]
    public int? Admins { get; init; }
    [Required(ErrorMessage = "Choose how many Coordinators."), Range(1, 10, ErrorMessage = "Coordinators per constituency: choose 1 to 10.")]
    public int? Coordinators { get; init; }
    [Required(ErrorMessage = "Choose how many Gate Officers."), Range(0, 999, ErrorMessage = "Gate Officers: choose 1 to 999, or no limit.")]
    public int? GateOfficers { get; init; }
}

/// <summary>[27-12-2026] Change 052: the numbers + the mailed code that confirms exactly them.</summary>
/// <summary>[01-01-2027] Change 054: the Developer's menu switches (Settings > Menus per role). TNS_SP_Navigation checks each against the pages
/// made for the role and the locked ones.</summary>
public class NavigationRequest
{
    [Required(ErrorMessage = "Choose at least one switch."), MinLength(1, ErrorMessage = "Choose at least one switch."), MaxLength(100)]
    public List<NavigationSwitch> Items { get; init; } = [];
}

/// <summary>[01-01-2027] Change 054: one switch: a page of a role, on or off.</summary>
public sealed class NavigationSwitch
{
    [Required, Range(1, 6)] public int? RoleId { get; init; }
    [Required, RegularExpression("^[a-z-]{2,40}$")] public string PageKey { get; init; } = string.Empty;
    [Required] public bool? IsOn { get; init; }
}

/// <summary>[01-01-2027] Change 054: the switches + the mailed code for exactly them.</summary>
public sealed class NavigationSaveRequest : NavigationRequest
{
    [Required(ErrorMessage = "Please ask for a code first.")] public Guid? ChallengeId { get; init; }
    [Required(ErrorMessage = "Enter the 6-digit code."), RegularExpression(@"^\d{6}$", ErrorMessage = "Enter the 6-digit code.")]
    public string Code { get; init; } = string.Empty;
}

public sealed class RoleLimitsSaveRequest : RoleLimitsRequest
{
    [Required(ErrorMessage = "Please ask for a code first.")] public Guid? ChallengeId { get; init; }
    [Required(ErrorMessage = "Enter the 6-digit code."), RegularExpression(@"^\d{6}$", ErrorMessage = "Enter the 6-digit code.")]
    public string Code { get; init; } = string.Empty;
}

/// <summary>[27-12-2026] Change 051: the mailed code that confirms a maintenance step of the Settings page (Delete the sign-in
/// history; Developer only).</summary>
public sealed class SettingsCodeRequest
{
    [Required(ErrorMessage = "Please ask for a code first.")] public Guid? ChallengeId { get; init; }
    [Required(ErrorMessage = "Enter the 6-digit code."), RegularExpression(@"^\d{6}$", ErrorMessage = "Enter the 6-digit code.")]
    public string Code { get; init; } = string.Empty;
}

/// <summary>
/// [24-12-2026] Change 029: one family member who comes with a Selected student (TNS_SP_Invitations save). A new one needs the Aadhaar
/// number and the photo; a change may leave them out to keep the saved ones (then RowVer names the opened version).
/// [25-12-2026] Change 038: the person's details moved to CeremonyPersonSaveRequest (shared with a school's ceremony staff);
/// a family member adds the relation.
/// </summary>
public sealed class FamilyMemberSaveRequest : CeremonyPersonSaveRequest
{
    [Range(1, byte.MaxValue, ErrorMessage = "Choose the relation.")] public byte RelationId { get; init; }
}

/// <summary>[25-12-2026] Change 038 (owner: "new members have to be registered like we did for family members"): one new staff
/// member of a Selected school who comes to the ceremony (TNS_SP_SchoolStaff save): the same details as a family member, with the designation.</summary>
public sealed class StaffMemberSaveRequest : CeremonyPersonSaveRequest
{
    [Range(1, byte.MaxValue, ErrorMessage = "Choose the designation.")] public byte DesignationId { get; init; }
}

/// <summary>[25-12-2026] Change 038 (owner: "For selecting the already signed in staff through check box"): the school's Staff
/// login comes to the ceremony (true) or not (false) (TNS_SP_SchoolStaff login).</summary>
public sealed class StaffLoginRequest
{
    public bool Coming { get; init; }
}

/// <summary>[25-12-2026] Change 038: what every person who comes to the ceremony gives (a family member, a school's staff member;
/// was the body of FamilyMemberSaveRequest). A new one needs the Aadhaar number and the photo; a change may leave them out.</summary>
public abstract class CeremonyPersonSaveRequest
{
    [Required(ErrorMessage = "Enter the name."), StringLength(100, MinimumLength = 2, ErrorMessage = "The name must have 2 to 100 letters.")]
    public string Name { get; init; } = string.Empty;
    /// <summary>[25-12-2026] change 033 (owner: "we forgot to add the gender of the family members"): dbo.Gender, every save.</summary>
    [Range(1, byte.MaxValue, ErrorMessage = "Choose the gender.")] public byte GenderId { get; init; }
    [Required(ErrorMessage = "Enter the mobile number."), RegularExpression("^[6-9][0-9]{9}$", ErrorMessage = "Enter a valid 10-digit mobile number.")]
    public string Phone { get; init; } = string.Empty;
    [TNServicesApp_API.Common.Security.Aadhaar] public string? Aadhaar { get; init; }
    [StringLength(20)] public string? RowVer { get; init; }
    /// <summary>512 x 512 JPEG (stored in Zoho) and its 128 x 128 copy (kept in the database), as for students.</summary>
    public IFormFile? Photo { get; init; }
    public IFormFile? PhotoSmall { get; init; }
    /// <summary>[25-12-2026] change 035 (owner: "include the one of the family members email ... mail is valid through passcode
    /// verification"): the family's e-mail, on one member only (empty = none). A new or changed address needs the 6-digit code
    /// mailed to it (POST family/email-code): EmailChallengeId + EmailCode.</summary>
    [StringLength(100, ErrorMessage = "The e-mail can have at most 100 letters."), EmailAddress(ErrorMessage = "Enter a valid e-mail address.")]
    public string? Email { get; init; }
    public Guid? EmailChallengeId { get; init; }
    [RegularExpression("^[0-9]{6}$", ErrorMessage = "Enter the 6-digit code from the e-mail.")] public string? EmailCode { get; init; }
}

/// <summary>[25-12-2026] Change 035: a 6-digit code to the family's e-mail before it is saved (TNS_SP_Invitations email-code).
/// [25-12-2026] Change 038: also a ceremony staff member's e-mail (TNS_SP_SchoolStaff email-code): the same three fields.</summary>
public sealed class FamilyEmailCodeRequest
{
    [Required(ErrorMessage = "Enter the e-mail."), StringLength(100, ErrorMessage = "The e-mail can have at most 100 letters."),
     EmailAddress(ErrorMessage = "Enter a valid e-mail address.")]
    public string Email { get; init; } = string.Empty;
    [Range(1, int.MaxValue)] public int? MemberId { get; init; }   // the member it is for (none = a new member)
    [StringLength(100)] public string? Name { get; init; }         // their name as typed: the mail greets them
}

/// <summary>[25-12-2026] Change 035 (owner: "give small verify button after entering the 6 digits code to verify"): the code
/// mailed to a family's e-mail, checked before Save (the save checks it again and uses it up). [25-12-2026] Change 038: and to a
/// ceremony staff member's e-mail.</summary>
public sealed class FamilyEmailVerifyRequest
{
    [Required(ErrorMessage = "Enter the e-mail."), StringLength(100, ErrorMessage = "The e-mail can have at most 100 letters."),
     EmailAddress(ErrorMessage = "Enter a valid e-mail address.")]
    public string Email { get; init; } = string.Empty;
    [Required] public Guid ChallengeId { get; init; }
    [Required(ErrorMessage = "Enter the 6-digit code from the e-mail."), RegularExpression("^[0-9]{6}$", ErrorMessage = "Enter the 6-digit code from the e-mail.")]
    public string Code { get; init; } = string.Empty;
}

/// <summary>[26-12-2026] Change 041: the coordinator's check of a Pending registration (TNS_SP_Students review). RowVer = the version the
/// student panel showed: what is approved is what was seen. The procedure checks the reason of a rejection (5 to 300 letters).</summary>
/// <summary>[01-01-2027] Change 057: why a Selected student can't come (5 to 300 letters; TNS_SP_Selection checks it again).</summary>
public sealed class CantComeRequest
{
    [Required(ErrorMessage = "Please write why the student can't come (at least 5 letters).")]
    [StringLength(300, MinimumLength = 5, ErrorMessage = "Please write why the student can't come (5 to 300 letters).")]
    public string Reason { get; init; } = string.Empty;
}

public sealed class StudentReviewRequest
{
    public bool Approve { get; init; }
    [StringLength(300, ErrorMessage = "The reason can have at most 300 letters.")] public string? Reason { get; init; }
    /// <summary>[01-01-2027] Change 056: Approve needs the approver's word that the home address matches the Aadhaar proof.</summary>
    public bool AddressChecked { get; init; }
    [Required, StringLength(20)] public string RowVer { get; init; } = string.Empty;
}

/// <summary>[26-12-2026] Change 044: the gate's ticks for one group (a student + family, or a school's staff), TNS_SP_Attendance check. Token =
/// the version the drawer showed; People = every person of the group with present true (checked in) or false. The procedure checks
/// the list is the group's whole list now and the version under a lock, so two gate officers never overwrite each other.</summary>
public sealed class AttendanceCheckRequest
{
    [Required, StringLength(20)] public string Token { get; init; } = string.Empty;
    [Required, MinLength(1), MaxLength(60)] public List<AttendanceMark> People { get; init; } = [];
}

/// <summary>[26-12-2026] Change 044: one person's tick. Kind 1 the student, 2 a family member, 3 a school's staff row.</summary>
public sealed class AttendanceMark
{
    [Range(1, 3)] public int Kind { get; init; }
    [Range(1, int.MaxValue)] public int Id { get; init; }
    public bool Present { get; init; }
}

/// <summary>[02-01-2027] New (change 069): data recovery on or off (Settings > Data recovery, the Developer; TNS_SP_Backup switch).</summary>
public sealed class BackupSwitchRequest
{
    [Required(ErrorMessage = "Choose on or off.")] public bool? On { get; init; }
}

/// <summary>A setting's new whole number (TNS_SP_Lists checks its limits and who may change it).</summary>
public sealed class SettingSaveRequest
{
    [Range(0, 100000, ErrorMessage = "Enter a whole number.")] public int Value { get; init; }
}

/// <summary>
/// [02-01-2027] New (change 066, owner: "all the levels of code must be configured cleanly to increase and decrease the options
/// through settings page" + "for this process no need code verification before applying changes"): the kinds of mailed code whose
/// numbers change (Settings > Mailed codes). TNS_SP_Lists code-limits-save checks them again (and dbo.CodeLimits' CHECKs).
/// </summary>
public sealed class CodeLimitsRequest
{
    [Required(ErrorMessage = "Change at least one number."), MinLength(1, ErrorMessage = "Change at least one number."), MaxLength(6)]
    public List<CodeLimitItem> Kinds { get; init; } = [];
}

/// <summary>[02-01-2027] Change 066: one kind of code (a MailCodes purpose) and its three numbers, in the same ranges as the table.</summary>
public sealed class CodeLimitItem
{
    [Required, RegularExpression("^(sign-in|reset|ceremony|settings|family-email|staff-email)$", ErrorMessage = "Choose a kind of code.")]
    public string Purpose { get; init; } = string.Empty;
    [Required(ErrorMessage = "Codes an hour: choose 3 to 20."), Range(3, 20, ErrorMessage = "Codes an hour: choose 3 to 20.")]
    public int? PerHour { get; init; }
    [Required(ErrorMessage = "Minutes a code works: choose 5 to 30."), Range(5, 30, ErrorMessage = "Minutes a code works: choose 5 to 30.")]
    public int? Minutes { get; init; }
    [Required(ErrorMessage = "Wrong tries: choose 3 to 10."), Range(3, 10, ErrorMessage = "Wrong tries: choose 3 to 10.")]
    public int? MaxWrongTries { get; init; }
}
