using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;
using Microsoft.AspNetCore.RateLimiting;
using TNServicesApp_API.Common.Auth;
using TNServicesApp_API.Common.Http;
using TNServicesApp_API.Common.Mail;
using TNServicesApp_API.Common.Realtime;
using TNServicesApp_API.Common.Security;
using TNServicesApp_API.Common.Storage;
using TNServicesApp_API.Domains.Education.Documents;
using TNServicesApp_API.Domains.Education.Models;
using TNServicesApp_API.Domains.Education.Repositories;

namespace TNServicesApp_API.Domains.Education.Controllers;

/// <summary>
/// [25-12-2026] New (change 038; owner: "need to setup staff ceremony invitation setup to register their details ... follow the same
/// procedure for staff members who are all coming for ceremony like students and family members we did. Like sending mail and
/// downloading the pdf, resend option"). The ceremony staff of a Selected school (one of its students ranked 1 to 3), TNS_020:
///   GET    /                         the list: the school, the Staff login's tick, the new members, the limit, the confirmation
///                                    (every role; the Gate Officer view-only for a Selected school, without phones or e-mails)
///   PUT    /login                    the school's Staff login comes (ticked) or not (owner: "check the box if not leave it uncheck")
///   POST   /, PUT /{memberId}        a new staff member (as a family member + designation) / a change (files optional)
///   DELETE /{memberId}               a member removed (their photo too)
///   POST   /email-code, /email-code/verify   the member's e-mail proven with a 6-digit code before it is saved
///   POST   /invitation/confirm, /invitation/resend   ONE invitation for the school (one PDF, one pass code) to the Staff login
///                                    (else the constituency's Coordinator) and to the new member's checked e-mail (Developer,
///                                    Super Admin, Admin; the Confirm invitations rule; at most Settings InvitationResendsPerDay again)
///   GET    /invitation/pdf           the confirmed invitation again (whoever may see the school, not the Gate Officer; audited)
///   GET    /api/education/staff-attendance   the Selected schools of the ceremony with their staff (the gate's list)
///   GET    /api/education/staff-results      [26-12-2026] change 040: the Results page's School staff tab (constituency -> its
///                                    Selected schools -> the invitation; Developer, Super Admin, Admin, the area's Coordinator)
/// Who: the school's own Staff login, the constituency's Coordinator, Admin, Super Admin, Developer (TNS_FN_VisibleSchools);
/// TNS_020 decides when (invitations allowed, not confirmed, the school still Selected) and checks every limit again.
/// </summary>
[Route("api/education/schools/{schoolId:int:range(1,2147483647)}/staff")]
[Authorize]
[DomainAccess(DomainCodes.Education)]
[PermissionAccess(Roles.Developer, Roles.SuperAdmin, Roles.Admin, Roles.Coordinator, Roles.Staff)]
public sealed class EducationSchoolStaffController(IEducationRegistryRepository registry, PhotoStore photos, IRealtimeNotifier realtime,
                                                   MailOutbox outbox, MailHeadings headings, AuthStore auth, MailMonitor mailMonitor, DataCrypto crypto)   // [27-12-2026] + headings
    : CeremonyControllerBase(registry, photos, realtime, outbox, headings, auth, mailMonitor, crypto)
{
    private const string StaffFolder = "education/school-staff/photos/";   // TNS_020 accepts only this folder
    private const string Kind = "staff";                                   // the live update's name (TNS_013 uses it too)

    [HttpGet]
    [PermissionAccess]   // every role, the Gate Officer too (view only; TNS_020 decides)
    public async Task<IActionResult> List(int schoolId, CancellationToken ct) => FromSql(await Registry.SchoolStaffAsync(Me, schoolId, ct));

    /// <summary>The Staff login ticked (needs their photo and Aadhaar number, room under the limit) or unticked.</summary>
    [HttpPut("login")]
    public async Task<IActionResult> SetLogin(int schoolId, [FromBody] StaffLoginRequest r, CancellationToken ct)
    {
        var result = await Registry.SetStaffLoginAsync(Me, schoolId, r.Coming, Ip, ct);
        if (!result.IsSuccess) return Failure(result.Code);
        Changed(Kind, result.Data);
        return Success(new { coming = r.Coming }, r.Coming ? "The Staff login comes to the ceremony." : "The Staff login won't come to the ceremony.");
    }

    [HttpPost]
    [EnableRateLimiting(RateLimitPolicies.Upload)]
    [RequestSizeLimit(PdfRules.MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = PdfRules.MaxRequestBytes)]
    public Task<IActionResult> Add(int schoolId, [FromForm] StaffMemberSaveRequest request, CancellationToken ct)
    {
        if (request.Photo is null || request.PhotoSmall is null) return Task.FromResult(Failure(ErrorCodes.PhotoRequired));
        if (string.IsNullOrWhiteSpace(request.Aadhaar)) return Task.FromResult(Failure(ErrorCodes.AadhaarRequired));
        return SaveAsync(schoolId, null, request, "Staff member added.", ct);
    }

    [HttpPut("{memberId:int}")]
    [EnableRateLimiting(RateLimitPolicies.Upload)]
    [RequestSizeLimit(PdfRules.MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = PdfRules.MaxRequestBytes)]
    public Task<IActionResult> Change(int schoolId, int memberId, [FromForm] StaffMemberSaveRequest request, CancellationToken ct) =>
        SaveAsync(schoolId, memberId, request, "Saved.", ct);

    [HttpDelete("{memberId:int}")]
    public Task<IActionResult> Remove(int schoolId, int memberId, CancellationToken ct) =>
        RemovePersonAsync(() => Registry.RemoveStaffAsync(Me, schoolId, memberId, Ip, ct), Kind, "Staff member removed.");

    [HttpPost("email-code")]
    [EnableRateLimiting(RateLimitPolicies.Login)]   // a mail for every click: the strict per-person limit
    public Task<IActionResult> EmailCode(int schoolId, [FromBody] FamilyEmailCodeRequest r, CancellationToken ct) =>
        SendEmailCodeAsync(r, EmailTemplates.StaffEmailCode, (email, name, challengeId, hash, mail) =>
            Registry.StaffEmailCodeAsync(Me, schoolId, email, r.MemberId, name, challengeId, hash, mail, Ip, ct), ct);

    [HttpPost("email-code/verify")]
    [EnableRateLimiting(RateLimitPolicies.Login)]   // guessing codes: the strict per-person limit
    public Task<IActionResult> VerifyEmailCode(int schoolId, [FromBody] FamilyEmailVerifyRequest r, CancellationToken ct) =>
        VerifyEmailCodeAsync(r, CodePurpose.StaffEmail, ErrorCodes.StaffEmailCodeInvalid, ct);

    [HttpPost("invitation/confirm")]
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin, Roles.Admin)]
    [EnableRateLimiting(RateLimitPolicies.Upload)]   // a PDF is made for every click
    public Task<IActionResult> Confirm(int schoolId, CancellationToken ct) => SendAsync(schoolId, again: false, ct);

    [HttpPost("invitation/resend")]
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin, Roles.Admin)]
    [EnableRateLimiting(RateLimitPolicies.Upload)]
    public Task<IActionResult> Resend(int schoolId, CancellationToken ct) => SendAsync(schoolId, again: true, ct);

    /// <summary>The confirmed invitation's PDF, the same as mailed (the stored pass code and confirmation time).</summary>
    [HttpGet("invitation/pdf")]
    [EnableRateLimiting(RateLimitPolicies.Upload)]   // a PDF is drawn for every click
    public async Task<IActionResult> Pdf(int schoolId, CancellationToken ct)
    {
        var data = await Registry.StaffInvitationPdfDataAsync(Me, schoolId, Ip, ct);
        if (!data.IsSuccess) return Failure(data.Code);
        var d = data.Data.Deserialize<StaffInvitationData>(JsonSerializerOptions.Web);
        if (d?.PassCode is not { } pass) return Failure(ErrorCodes.NotFound);
        if (await PhotosAsync(d.Staff.Select(s => s.PhotoKey), ct) is not { } found) return Failure(ErrorCodes.StorageUnavailable);
        Response.Headers.CacheControl = "no-store";   // personal data: never kept by the browser or a proxy
        return File(InvitationPdf.BuildStaff(d, pass, found, d.ConfirmedAt?.UtcDateTime ?? DateTime.UtcNow), "application/pdf", InvitationPdf.FileName(d.School));
    }

    /// <summary>The ceremony's Selected schools with the staff coming and the pass code once confirmed (the gate's list).</summary>
    [HttpGet("/api/education/staff-attendance")]
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin, Roles.Admin, Roles.GateOfficer)]
    public async Task<IActionResult> Attendance(CancellationToken ct) => FromSql(await Registry.StaffAttendanceAsync(Me, ct));

    /// <summary>[26-12-2026] Change 040 (owner: "In the Results menu, add extra tab for staffs. same nested table structure concept
    /// only, parent is selected constituency and inside its selected schools"): the constituencies with Selected schools, each
    /// school with what its Invitation cell needs. Confirm / Send again / the PDF stay the routes above.</summary>
    [HttpGet("/api/education/staff-results")]
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin, Roles.Admin, Roles.Coordinator)]
    public async Task<IActionResult> Results(CancellationToken ct) => FromSql(await Registry.StaffResultsAsync(Me, ct));

    private Task<IActionResult> SaveAsync(int schoolId, int? memberId, StaffMemberSaveRequest r, string message, CancellationToken ct) =>
        SavePersonAsync(r, StaffFolder, CodePurpose.StaffEmail, ErrorCodes.StaffEmailCodeInvalid, Kind, message,
            (photo, emailHash) => Registry.SaveStaffAsync(Me, schoolId, memberId, r, photo, emailHash, Ip, ct), ct);

    /// <summary>Confirm and Send again: TNS_020 confirm-data says what the PDF shows and to whom; the PDF is made here with every
    /// photo (or nothing is sent: the gate checks faces); confirm queues the mail(s) and records them in one step, only if nothing
    /// changed meanwhile (version). "Invitation confirmed" shows once Brevo has taken the mails (TNS_013 -> the live update).</summary>
    private async Task<IActionResult> SendAsync(int schoolId, bool again, CancellationToken ct)
    {
        var data = await Registry.StaffInvitationDataAsync(Me, schoolId, again, ct);
        if (!data.IsSuccess) return Failure(data.Code);
        if (data.Data.Deserialize<StaffInvitationData>(JsonSerializerOptions.Web) is not { } d) return Failure(ErrorCodes.NotFound);
        if (await PhotosAsync(d.Staff.Select(s => s.PhotoKey), ct) is not { } found) return Failure(ErrorCodes.StorageUnavailable);

        var at = DateTime.UtcNow;
        var staff = d.Staff.Select(s => new MailPerson(s.Name, s.Gender is null ? s.Designation : $"{s.Designation} · {s.Gender}")).ToArray();
        var ceremony = InvitationPdf.Ceremony(d.Event);
        var school = $"{d.School.Code} {d.School.Name}";
        var role = d.To.RoleId == 4 ? "Coordinator" : "Staff";
        var member = d.MemberTo;   // none: only the Staff login comes, so one mail
        var heading = Heading(ceremony);   // [27-12-2026] the ceremony on top of both mails
        var result = await WithPassCodeAsync(d.PassCode, pass =>
        {
            var pdf = InvitationPdf.BuildStaff(d, pass, found, at);
            var file = new MailFile(InvitationPdf.FileName(d.School), (pdf.Length + 1023) / 1024);
            var shown = InvitationPdf.Show(pass);
            var mail = Outbox.Pack(EmailTemplates.StaffInvitation(heading, d.To.Name, ceremony, school, shown, staff,
                member is null ? null : new MailPerson(member.Name, AuthService.MaskEmail(member.Email)), d.ActorName, at, file, again), pdf, file.Name);
            var memberMail = member is null ? null
                : Outbox.Pack(EmailTemplates.StaffInvitationForMember(heading, member.Name, ceremony, school, shown, staff, d.To.Name, role, file, again), pdf, file.Name);
            return Registry.ConfirmStaffInvitationAsync(Me, schoolId, pass, d.Version, mail, memberMail, again, Ip, ct);
        });
        if (!result.IsSuccess) return Failure(result.Code);
        Outbox.Wake();   // the mails go out now
        Changed(Kind, result.Data);
        var to = member is null ? d.To.Name : $"{d.To.Name} and {member.Name}";
        return Success(new { status = 1 }, again
            ? $"Sending the staff invitation again to {to}, with the latest details and the same pass code. It shows Invitation confirmed once the mails have gone."
            : $"Sending the staff invitation to {to}. It shows Invitation confirmed once the mails have gone.");
    }
}
