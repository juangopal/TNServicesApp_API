using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;
using Microsoft.AspNetCore.RateLimiting;
using TNServicesApp_API.Common.Auth;   // [25-12-2026] change 035: the family e-mail code (AuthStore, AuthService, CodePurpose)
using TNServicesApp_API.Common.Http;
using TNServicesApp_API.Common.Mail;   // [25-12-2026] change 034: the final invitation's mail
using TNServicesApp_API.Common.Realtime;   // [21-12-2026] live update
using TNServicesApp_API.Common.Security;
using TNServicesApp_API.Common.Storage;
using TNServicesApp_API.Domains.Education.Documents;   // [25-12-2026] change 034: the invitation PDF
using TNServicesApp_API.Domains.Education.Models;
using TNServicesApp_API.Domains.Education.Repositories;

namespace TNServicesApp_API.Domains.Education.Controllers;

/// <summary>
/// [20-12-2026] New (change 021). Student registration, for every role in their own area (TNS_SP_Students with
/// dbo.TNS_FN_VisibleSchools): Staff register their school's students; the others watch and can step in.
///   POST /list  one page (search, filters, sort, paging in SQL)     GET /{id}       one student with marks
///   POST /      a form: details + photo + mark sheet PDF             PUT /{id}       a correction (files optional)
///   GET  /dashboard  everything the dashboard shows, for my area, in one answer
///   POST /subject-toppers/{standard}/{groupId}/{code}   [27-12-2026] change 048: the dashboard's "View all" - one subject's whole
///        first 3 places in my area, a page at a time (every role, the Gate Officer too, as the dashboard)
///   GET  /results?standard=10, /results/{constituencyId}?standard=10   [24-12-2026] the Results page (change 027, TNS_SP_Results)
///   GET  /past-results, /past-results/{eventId}?standard=10, /past-results/{eventId}/{constituencyId}?standard=10   [27-12-2026]
///        change 050: the Previous ceremonies page - the closed ceremonies, and one's kept final rankings (the Developer only)
///   GET  /{id}/family, POST /{id}/family, PUT /{id}/family/{memberId}, DELETE /{id}/family/{memberId}
///        [24-12-2026] change 029: the family members who come with a Selected student (TNS_SP_Invitations; every role: the procedure
///        decides who may see and change the list, and when)
///   GET  /attendance?standard=10   [25-12-2026] change 032: the ceremony attendance list (Developer, Super Admin, Admin,
///        Gate Officer; TNS_SP_Results "attendance")
///   POST /{id}/invitation/confirm   [25-12-2026] change 034: the final invitation (Developer, Super Admin, Admin): the PDF is made
///        here, mailed through the outbox to the person who registered the student (TNS_SP_Invitations confirm-data / confirm)
///        [25-12-2026] change 035: and to the family's checked e-mail (two mails, the same PDF)
///   POST /{id}/family/email-code    [25-12-2026] change 035: a 6-digit code to the family's e-mail before it is saved
///   POST /{id}/family/email-code/verify  [25-12-2026] change 035: the code checked (the Verify button), before Save
///   GET  /{id}/invitation/pdf       [25-12-2026] change 035: the confirmed invitation's PDF (whoever may see the student, not the
///        Gate Officer; once both mails have gone; audited)
///   POST /{id}/review               [26-12-2026] change 041: the coordinator's check of a Pending registration - approve, or
///        reject with the reason (Developer, Super Admin, Admin, Coordinator; TNS_SP_Students review). A Staff registration is Pending until
///        then; the Coordinator / the school's Staff are told at once (pop-up)
///   POST /{id}/cant-come, POST /{id}/cant-come/undo, GET + POST /{id}/next-rank   [01-01-2027] change 057: a Selected student who
///        can't come ("Invitation cancelled" mails when the invitation went), undo, the next rank and inviting it (Developer, Super
///        Admin, Admin; TNS_SP_Selection)
/// [25-12-2026] Change 032, who: the roles that register students (every route unless it says otherwise); the Gate Officer
/// only reads the dashboard, the results figures, a Selected student's family list and the attendance list.
/// Files: both are checked before anything is uploaded, then uploaded together to Zoho (education/students/photos/ and
/// education/students/marks/); if the database refuses the student, they are removed again (PhotoStore.RecordAsync).
/// [25-12-2026] Change 038: the family steps (e-mail code, save, remove, pass code, PDF photos) are shared with a school's ceremony
/// staff through CeremonyControllerBase (was written here); the routes and answers are unchanged.
/// </summary>
[Route("api/education/students")]
[Authorize]
[DomainAccess(DomainCodes.Education)]
[PermissionAccess(Roles.Developer, Roles.SuperAdmin, Roles.Admin, Roles.Coordinator, Roles.Staff)]   // [25-12-2026] change 032: not the Gate Officer
public sealed class EducationStudentsController(IEducationRegistryRepository registry, PhotoStore photos, IRealtimeNotifier realtime,
                                                MailOutbox outbox, MailHeadings headings, AuthStore auth, MailMonitor mailMonitor, DataCrypto crypto,   // [27-12-2026] + headings
                                                InvitationSender sender)   // [01-01-2027] change 055: Confirm / Send again (shared with the background send)
    : CeremonyControllerBase(registry, photos, realtime, outbox, headings, auth, mailMonitor, crypto)   // [25-12-2026] change 038: the shared steps (was ApiControllerBase)
{
    private const string PhotoFolder = "education/students/photos/", SheetFolder = "education/students/marks/", SheetName = "mark-sheet.pdf";
    private const string ProofFolder = "education/students/aadhaar/";   // [01-01-2027] change 056: the students' Aadhaar proofs (encrypted)
    private const long SaveMaxBytes = PdfRules.MaxRequestBytes + ProofRules.MaxBytes;   // [01-01-2027] photo + mark sheet + Aadhaar proof + the fields
    private const string FamilyFolder = "education/family/photos/";   // [24-12-2026] change 029 (TNS_SP_Invitations accepts only this folder)

    [HttpPost("list")]
    public async Task<IActionResult> List([FromBody] PagedRequest request, CancellationToken ct) =>
        FromSql(await Registry.StudentsAsync(Me, request, ct));

    [HttpGet("{studentId:long}")]
    public async Task<IActionResult> Get(long studentId, CancellationToken ct) => FromSql(await Registry.StudentAsync(Me, studentId, ct));

    [HttpGet("dashboard")]
    [PermissionAccess]   // [25-12-2026] every role, the Gate Officer too (TNS_SP_Students decides the area)
    public async Task<IActionResult> Dashboard(CancellationToken ct) => FromSql(await Registry.DashboardAsync(Me, ct));

    /// <summary>[27-12-2026] Change 048 (owner: a tie at 1st / 2nd / 3rd shows in full): every student of one subject's 3 highest
    /// marks in my area, a page at a time (search: name or school). groupId: 0 for 10th, the 12th group otherwise (TNS_SP_Students checks
    /// the pair and decides the area, as the dashboard; no photos for the Gate Officer).</summary>
    [HttpPost("subject-toppers/{standard:int:range(10,12)}/{groupId:int:range(0,255)}/{code:int:range(1,255)}")]
    [PermissionAccess]   // every role, the Gate Officer too (as the dashboard)
    public async Task<IActionResult> SubjectToppers(int standard, int groupId, int code, [FromBody] PagedRequest request, CancellationToken ct) =>
        FromSql(await Registry.SubjectToppersAsync(Me, standard, groupId, code, request, ct));

    /// <summary>[24-12-2026] Change 027, the Results page: the constituencies ranked by their best student (standard 10 or 12).
    /// TNS_SP_Results works out every rank by the ceremony's ranking option; a Coordinator gets their own constituency; Staff none.</summary>
    [HttpGet("results")]
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin, Roles.Admin, Roles.Coordinator, Roles.GateOfficer)]   // [25-12-2026] + Gate Officer: the dashboard's results figures
    public async Task<IActionResult> Results([FromQuery] int standard, CancellationToken ct) =>
        FromSql(await Registry.ResultsAsync(Me, standard, null, ct));

    /// <summary>[24-12-2026] Change 027: one constituency's students ranked (rank, Selected = rank 1-3, who registered them).</summary>
    [HttpGet("results/{constituencyId:int:range(1,32767)}")]
    [NavPage("results")]   // [01-01-2027] change 054: refused when the Developer switched this page off for the role (the overview above stays: the dashboard shows it too)
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin, Roles.Admin, Roles.Coordinator)]
    public async Task<IActionResult> ConstituencyResults(int constituencyId, [FromQuery] int standard, CancellationToken ct) =>
        FromSql(await Registry.ResultsAsync(Me, standard, (short)constituencyId, ct));

    /// <summary>[27-12-2026] Change 050, the Previous ceremonies page (owner: "new menu which is for holding previous ceremony
    /// students registered data"; "this menu only for developer role only right now, in the future we may give access to the super
    /// admin"): the closed ceremonies, newest first. Super Admin later = add it here, in the two routes below, in TNS_SP_Results and in the
    /// app's menu. TNS_SP_Results checks the role again.</summary>
    [HttpGet("past-results")]
    [PermissionAccess(Roles.Developer)]
    [NavPage("previous-ceremonies")]   // [01-01-2027] change 054: refused when the Developer switched this page off for the role
    public async Task<IActionResult> PastCeremonies(CancellationToken ct) =>
        FromSql(await Registry.PastResultsAsync(Me, null, null, null, ct));

    /// <summary>[27-12-2026] Change 050: a closed ceremony's constituencies ranked, as on the Results page, from the final list kept
    /// when it closed (another status: NOT_FOUND).</summary>
    [HttpGet("past-results/{eventId:int:range(1,32767)}")]
    [PermissionAccess(Roles.Developer)]
    [NavPage("previous-ceremonies")]   // [01-01-2027] change 054: refused when the Developer switched this page off for the role
    public async Task<IActionResult> PastResults(int eventId, [FromQuery] int standard, CancellationToken ct) =>
        FromSql(await Registry.PastResultsAsync(Me, (short)eventId, standard, null, ct));

    /// <summary>[27-12-2026] Change 050: one constituency's ranked students of a closed ceremony (its kept final list).</summary>
    [HttpGet("past-results/{eventId:int:range(1,32767)}/{constituencyId:int:range(1,32767)}")]
    [PermissionAccess(Roles.Developer)]
    [NavPage("previous-ceremonies")]   // [01-01-2027] change 054: refused when the Developer switched this page off for the role
    public async Task<IActionResult> PastConstituencyResults(int eventId, int constituencyId, [FromQuery] int standard, CancellationToken ct) =>
        FromSql(await Registry.PastResultsAsync(Me, (short)eventId, standard, (short)constituencyId, ct));

    /// <summary>[25-12-2026] Change 032: the ceremony attendance list of the current ceremony (standard 10 or 12).</summary>
    [HttpGet("attendance")]
    [NavPage("attendance")]   // [01-01-2027] change 054: refused when the Developer switched this page off for the role
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin, Roles.Admin, Roles.GateOfficer)]
    public async Task<IActionResult> Attendance([FromQuery] int standard, CancellationToken ct) =>
        FromSql(await Registry.AttendanceAsync(Me, standard, ct));

    [HttpPost]
    [EnableRateLimiting(RateLimitPolicies.Upload)]
    [RequestSizeLimit(SaveMaxBytes)]   // [01-01-2027] + the Aadhaar proof (056)
    [RequestFormLimits(MultipartBodyLengthLimit = SaveMaxBytes)]
    public Task<IActionResult> Create([FromForm] StudentSaveRequest request, CancellationToken ct)
    {
        if (request.Photo is null || request.PhotoSmall is null) return Task.FromResult(Failure(ErrorCodes.PhotoRequired));
        if (request.MarkSheet is null) return Task.FromResult(Failure(ErrorCodes.MarkSheetRequired));
        if (request.AadhaarProof is null) return Task.FromResult(Failure(ErrorCodes.AadhaarProofRequired));   // [01-01-2027] change 056
        return SaveAsync(null, request, "Student registered.", ct);
    }

    [HttpPut("{studentId:long}")]
    [EnableRateLimiting(RateLimitPolicies.Upload)]
    [RequestSizeLimit(SaveMaxBytes)]   // [01-01-2027] + the Aadhaar proof (056)
    [RequestFormLimits(MultipartBodyLengthLimit = SaveMaxBytes)]
    public Task<IActionResult> Update(long studentId, [FromForm] StudentSaveRequest request, CancellationToken ct) =>
        SaveAsync(studentId, request, "Saved.", ct);

    private async Task<IActionResult> SaveAsync(long? studentId, StudentSaveRequest r, string message, CancellationToken ct)
    {
        var pdf = r.MarkSheet is null ? null : PdfRules.Check(r.MarkSheet);   // a wrong file is refused before any upload
        var proof = r.AadhaarProof is null ? default : ProofRules.Check(r.AadhaarProof);   // [01-01-2027] change 056: the same for the Aadhaar proof
        var perDay = await FilesPerDayAsync(ct);   // [21-12-2026] the Super Admin's daily limit (Settings page)
        var photoTask = r.Photo is null && r.PhotoSmall is null ? Task.FromResult<PhotoFile?>(null) : SavePhotoAsync(r, perDay, ct);
        if (photoTask.IsFaulted) await photoTask;   // a wrong photo (checked before its upload): nothing was stored
        var sheetTask = pdf is null ? Task.FromResult<PdfFile?>(null) : SavePdfAsync(pdf, perDay, ct);
        // [01-01-2027] change 056: the Aadhaar proof, encrypted, uploaded with the other two
        var proofTask = proof.Bytes is null ? Task.FromResult<SecretFile?>(null) : SaveProofAsync(proof, perDay, ct);
        try { await Task.WhenAll(photoTask, sheetTask, proofTask); }   // the uploads at the same time
        catch
        {
            Photos.RemoveAll([Stored(photoTask)?.StorageKey, Stored(sheetTask)?.StorageKey, Stored(proofTask)?.StorageKey]);   // the ones that did get stored
            throw;
        }

        var (photo, sheet, aadhaarProof) = (photoTask.Result, sheetTask.Result, proofTask.Result);
        var result = await Photos.RecordAsync([photo?.StorageKey, sheet?.StorageKey, aadhaarProof?.StorageKey],
                                              () => Registry.SaveStudentAsync(Me, studentId, r, photo, sheet, aadhaarProof, Ip, ct));
        if (!result.IsSuccess) return Failure(result.Code);
        // [21-12-2026] live update: open dashboards and lists of this area refresh (numbers only; never blocks the answer)
        Changed("students", result.Data);   // [25-12-2026] 038: the shared push (school, constituency, by, home)
        // [26-12-2026] change 041: a Staff registration waits for the coordinator's check (Pending, status 3). The Coordinator is told
        // at once (a new one, or a rejected one corrected: the procedure names them) and the answer says it waits
        var status = Number(result.Data, "status");
        Tell(result.Data, "student.pending", studentId is null ? "A new registration to check" : "A corrected registration to check",
             $"{Who(result.Data)} waits for your check: Students, Pending tab.");
        if (status == 3) message = studentId is null ? "Registered. It now waits for the coordinator's check." : "Saved. It waits for the coordinator's check.";
        // the browser gets the number, the total and the status, not where the files are kept
        return Success(new { studentId = result.Data.GetProperty("studentId").GetInt64(), total = result.Data.GetProperty("total").GetInt32(), status }, message);
    }

    /// <summary>[26-12-2026] Change 041 (the coordinator's check; owner: "their coordinator (officially but all other
    /// developer,superadmin and admin will this rights to approve,reject ...) will have to verify the registration and approve it ...
    /// or else rejected with reason. if rejected then it'll go again to the respective staff to review for correction to resubmit the
    /// details"). TNS_SP_Students review decides who (an approver in their area), when (Pending; not while the rank list is final) and which
    /// version (the one the panel showed). The school's Staff login is told at once; every open list and dashboard refreshes.</summary>
    [HttpPost("{studentId:long}/review")]
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin, Roles.Admin, Roles.Coordinator)]
    public async Task<IActionResult> Review(long studentId, [FromBody] StudentReviewRequest request, CancellationToken ct)
    {
        var result = await Registry.ReviewStudentAsync(Me, studentId, request, Ip, ct);
        if (!result.IsSuccess) return Failure(result.Code);
        Changed("students", result.Data);
        var by = result.Data.TryGetProperty("byName", out var b) ? b.GetString() : null;
        if (request.Approve) Tell(result.Data, "student.approved", "Registration approved", $"{Who(result.Data)} was approved by {by}. It now counts in the ranks.");
        else Tell(result.Data, "student.rejected", "Registration rejected",
                  $"{Who(result.Data)} was rejected by {by}: {request.Reason?.Trim()} Please correct the details and save to send it again.");
        return Success(new { studentId, status = Number(result.Data, "status") },
                       request.Approve ? "Approved: it now counts in the ranks." : "Rejected: it is back with the school's staff for correction.");
    }

    // ------------------------------------------------------------------------------------------------------------------------
    // [01-01-2027] Change 057 (Group 1 point 4; owner: "If a Selected student does not come, the next in rank is invited ... integrate
    // it cleanly"; 4a "right now invite all of the same rank holders"; 4c an "Invitation cancelled" mail to the family and the
    // registrar). TNS_SP_Selection decides who (Developer, Super Admin, Admin), when (the current live ceremony, invitations allowed, Confirm
    // invitations on, so the ranks can't move; not after the gate check-in) and for which student; every change is audited there.

    /// <summary>[01-01-2027] Change 057: a Selected student can't come. When the invitation went (or is going), the person who got it and
    /// the family's checked e-mail get "Invitation cancelled" in the same save (the version names who is told now).</summary>
    [HttpPost("{studentId:long}/cant-come")]
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin, Roles.Admin)]
    public async Task<IActionResult> CantCome(long studentId, [FromBody] CantComeRequest request, CancellationToken ct)
    {
        var data = await Registry.SelectionAsync("cant-come-data", new { actorUserId = Me, studentId }, ct);
        if (!data.IsSuccess) return Failure(data.Code);
        if (data.Data.Deserialize<CantComeData>(JsonSerializerOptions.Web) is not { } d) return Failure(ErrorCodes.NotFound);
        var reason = request.Reason.Trim();
        MailPacket? mail = null, familyMail = null;
        if (d.Mailed && d.To is { } to)
        {
            var ceremony = InvitationPdf.Ceremony(d.Event);
            var heading = Heading(ceremony);
            mail = Outbox.Pack(EmailTemplates.InvitationCancelled(heading, to.Name, ceremony, d.Student.Name, d.Student.RegisterNo, d.Student.Standard,
                                                                  $"{d.Student.SchoolCode} {d.Student.SchoolName}", reason, d.ActorName ?? "", DateTime.UtcNow, d.FamilyTo is not null));
            if (d.FamilyTo is { } home)
                familyMail = Outbox.Pack(EmailTemplates.InvitationCancelledForFamily(heading, home.Name, ceremony, d.Student.Name, to.Name, to.RoleId == 4 ? "Coordinator" : "Staff"));
        }
        var result = await Registry.SelectionAsync("cant-come", new { actorUserId = Me, studentId, reason, version = d.Version, mail, familyMail, ipAddress = Ip }, ct);
        if (!result.IsSuccess) return Failure(result.Code == ErrorCodes.ReasonRequired ? ErrorCodes.CantComeReason : result.Code);   // its own words
        if (mail is not null) Outbox.Wake();   // the mails go out now
        SelectionChanged(result.Data);
        Tell(result.Data, "selection.cant_come", "Can't come", $"{Who(result.Data)} can't come to the ceremony: {reason}");
        return Success(new { studentId }, mail is null
            ? "Marked as not coming. You can now invite the next in rank."
            : $"Marked as not coming. Sending \"Invitation cancelled\" to {d.To!.Name}{(d.FamilyTo is { } f ? $" and {f.Name}" : "")}. You can now invite the next in rank.");
    }

    /// <summary>[01-01-2027] Change 057: the student is coming after all (only until someone was invited in their place).</summary>
    [HttpPost("{studentId:long}/cant-come/undo")]
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin, Roles.Admin)]
    public async Task<IActionResult> UndoCantCome(long studentId, CancellationToken ct)
    {
        var result = await Registry.SelectionAsync("cant-come-undo", new { actorUserId = Me, studentId, ipAddress = Ip }, ct);
        if (!result.IsSuccess) return Failure(result.Code);
        SelectionChanged(result.Data);
        Tell(result.Data, "selection.cant_come_undone", "Coming after all", $"{Who(result.Data)} is coming to the ceremony after all.");
        var sent = result.Data.TryGetProperty("invitationSent", out var s) && s.ValueKind == JsonValueKind.True;
        return Success(new { studentId }, sent
            ? "Selected again. The family was told the invitation is cancelled: use Send again so they get it back."
            : "Selected again.");
    }

    /// <summary>[01-01-2027] Change 057: who the next rank is (all of them when they share it), for the Invite next in rank drawer.</summary>
    [HttpGet("{studentId:long}/next-rank")]
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin, Roles.Admin)]
    public async Task<IActionResult> NextRank(long studentId, CancellationToken ct) =>
        FromSql(await Registry.SelectionAsync("next", new { actorUserId = Me, studentId }, ct));

    /// <summary>[01-01-2027] Change 057: every student of the next rank is invited in place of this can't-come student (once). They are
    /// Selected at once: their schools' Staff and the constituency's Coordinators are told; the family list and Confirm invitation
    /// follow as for any Selected student.</summary>
    [HttpPost("{studentId:long}/next-rank")]
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin, Roles.Admin)]
    public async Task<IActionResult> InviteNext(long studentId, CancellationToken ct)
    {
        var result = await Registry.SelectionAsync("invite-next", new { actorUserId = Me, studentId, ipAddress = Ip }, ct);
        if (!result.IsSuccess) return Failure(result.Code);
        SelectionChanged(result.Data);
        var names = new List<string>();
        foreach (var s in result.Data.GetProperty("students").EnumerateArray())
        {
            SelectionChanged(s);   // each one's school and places refresh too
            names.Add(s.GetProperty("name").GetString() ?? "");
        }
        var who = string.Join(", ", names);
        var rank = Number(result.Data, "rank");
        Tell(result.Data, "selection.invited_next", "Invited: next in rank",
             $"{who} (rank {rank}) {(names.Count == 1 ? "is" : "are")} invited to the ceremony in place of {Who(result.Data)}, who can't come.");
        return Success(new { studentId, invited = names.Count },
                       $"Invited {who} (rank {rank}). Add the family members, then confirm the invitation{(names.Count == 1 ? "" : "s")}.");
    }

    /// <summary>[24-12-2026] Change 029: a Selected student's family list with the limit and whether it may change now.</summary>
    [HttpGet("{studentId:long}/family")]
    [PermissionAccess]   // [25-12-2026] change 032: every role, the Gate Officer too (view only; TNS_SP_Invitations decides)
    public async Task<IActionResult> Family(long studentId, CancellationToken ct) => FromSql(await Registry.FamilyAsync(Me, studentId, ct));

    /// <summary>[24-12-2026] Change 029: add a family member (name, relation, mobile, Aadhaar number, photo).</summary>
    [HttpPost("{studentId:long}/family")]
    [EnableRateLimiting(RateLimitPolicies.Upload)]
    [RequestSizeLimit(PdfRules.MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = PdfRules.MaxRequestBytes)]
    public Task<IActionResult> AddFamily(long studentId, [FromForm] FamilyMemberSaveRequest request, CancellationToken ct)
    {
        if (request.Photo is null || request.PhotoSmall is null) return Task.FromResult(Failure(ErrorCodes.PhotoRequired));
        if (string.IsNullOrWhiteSpace(request.Aadhaar)) return Task.FromResult(Failure(ErrorCodes.AadhaarRequired));
        return SaveFamilyAsync(studentId, null, request, "Family member added.", ct);
    }

    /// <summary>[24-12-2026] Change 029: change a family member (a new photo or Aadhaar number only when given).</summary>
    [HttpPut("{studentId:long}/family/{memberId:int}")]
    [EnableRateLimiting(RateLimitPolicies.Upload)]
    [RequestSizeLimit(PdfRules.MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = PdfRules.MaxRequestBytes)]
    public Task<IActionResult> ChangeFamily(long studentId, int memberId, [FromForm] FamilyMemberSaveRequest request, CancellationToken ct) =>
        SaveFamilyAsync(studentId, memberId, request, "Saved.", ct);

    /// <summary>[25-12-2026] Change 035 (owner: "include the one of the family members email ... the time of family registration ...
    /// mail is valid through passcode verification"): a 6-digit code to the family's e-mail before it is saved. TNS_SP_Invitations checks the
    /// list may change, one e-mail per family and the hourly limit per family; the code's fingerprint covers the address, so it
    /// proves exactly that one. No code is made while the mail service refuses us (it could not arrive).</summary>
    [HttpPost("{studentId:long}/family/email-code")]
    [EnableRateLimiting(RateLimitPolicies.Login)]   // a mail for every click: the strict per-person limit
    public Task<IActionResult> FamilyEmailCode(long studentId, [FromBody] FamilyEmailCodeRequest r, CancellationToken ct) =>
        SendEmailCodeAsync(r, EmailTemplates.FamilyEmailCode, (email, name, challengeId, hash, mail) =>
            Registry.FamilyEmailCodeAsync(Me, studentId, email, r.MemberId, name, challengeId, hash, mail, Ip, ct), ct);   // [25-12-2026] 038: the shared steps

    /// <summary>[25-12-2026] Change 035 (owner: "give small verify button after entering the 6 digits code to verify with green
    /// color indication. And then we can click the save changes button"): the code is checked now (wrong tries count); Save
    /// checks it again (a proven code stays right, no try counted) and TNS_SP_Invitations uses it up within 30 minutes. The page's
    /// "verified" is only shown: nothing is saved here.</summary>
    [HttpPost("{studentId:long}/family/email-code/verify")]
    [EnableRateLimiting(RateLimitPolicies.Login)]   // guessing codes: the strict per-person limit
    public Task<IActionResult> VerifyFamilyEmailCode(long studentId, [FromBody] FamilyEmailVerifyRequest r, CancellationToken ct) =>
        VerifyEmailCodeAsync(r, CodePurpose.FamilyEmail, ErrorCodes.FamilyEmailCodeInvalid, ct);   // [25-12-2026] 038: the shared check

    /// <summary>[24-12-2026] Change 029: remove a family member (their photo is removed from storage too).</summary>
    [HttpDelete("{studentId:long}/family/{memberId:int}")]
    public Task<IActionResult> RemoveFamily(long studentId, int memberId, CancellationToken ct) =>
        RemovePersonAsync(() => Registry.RemoveFamilyAsync(Me, studentId, memberId, Ip, ct), "family", "Family member removed.");   // [25-12-2026] 038: shared

    /// <summary>[25-12-2026] Change 034 (owner: "confirm invitation link to be clicked. Which will send the final invitation mail to
    /// their respective registered staff or coordinator ... Once the mail is sent ... "Invitation confirmed""). TNS_SP_Invitations checks who
    /// may (Developer, Super Admin, Admin), when (the Confirm invitations rule, a Selected student, not confirmed yet) and to whom,
    /// and gives what the PDF shows; the PDF is made here with the photos from storage (all of them, or nothing is sent: the gate
    /// checks faces); confirm queues the mail with the PDF and records it in one step, only if nothing changed meanwhile (version).
    /// "Invitation confirmed" shows once Brevo has taken the mail (TNS_SP_MailOutbox sent -> the live update from the mail sender).</summary>
    [HttpPost("{studentId:long}/invitation/confirm")]
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin, Roles.Admin)]
    [EnableRateLimiting(RateLimitPolicies.Upload)]   // a PDF is made for every click
    public Task<IActionResult> ConfirmInvitation(long studentId, CancellationToken ct) => SendInvitationAsync(studentId, again: false, ct);

    /// <summary>[25-12-2026] Change 036 (owner: "put an option to resend the invitation mail icon. because if anything to be updated
    /// at the last minute so that will be helpful"): as Confirm, with resend: a NEW PDF from what is saved now, the SAME pass code,
    /// both mails again, each saying it is an updated copy. TNS_SP_Invitations decides who (Developer, Super Admin, Admin), when (both mails
    /// of the last send went: INVITATION_NOT_SENT) and how often (Settings InvitationResendsPerDay times in 24 hours, default 3: RESEND_LIMIT; [25-12-2026] change 037).</summary>
    [HttpPost("{studentId:long}/invitation/resend")]
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin, Roles.Admin)]
    [EnableRateLimiting(RateLimitPolicies.Upload)]   // a PDF is made for every click
    public Task<IActionResult> ResendInvitation(long studentId, CancellationToken ct) => SendInvitationAsync(studentId, again: true, ct);

    // [25-12-2026] change 036: Confirm and Send again share one path (was the body of ConfirmInvitation)
    // [01-01-2027] change 055: the steps moved, unchanged, to InvitationSender (shared with "send the updated invitation to
    // everyone"); here: who and when (the routes above), the live update, the words
    private async Task<IActionResult> SendInvitationAsync(long studentId, bool again, CancellationToken ct)
    {
        var sent = await sender.StudentAsync(Me, Ip, studentId, again, onlyOutdated: false, ct);
        if (!sent.Result.IsSuccess) return Failure(sent.Result.Code);
        Changed("invitation", sent.Result.Data);
        return Success(new { status = 1 }, sent.Message);
    }

    /// <summary>[25-12-2026] Change 035 (owner: "Once invitation confirmed then the respective staff or coordinator will have download
    /// icon to download the full pdf of student simply for the entrance checking purpose"): the confirmed invitation's PDF again, the
    /// same as mailed (the stored pass code and confirmation time). TNS_SP_Invitations pdf-data decides who (whoever may see the student; not
    /// the Gate Officer) and when (both mails gone, the student still Selected), and records the download.</summary>
    [HttpGet("{studentId:long}/invitation/pdf")]
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin, Roles.Admin, Roles.Coordinator, Roles.Staff)]
    [EnableRateLimiting(RateLimitPolicies.Upload)]   // a PDF is drawn for every click
    public async Task<IActionResult> InvitationPdfFile(long studentId, CancellationToken ct)
    {
        var data = await Registry.InvitationPdfDataAsync(Me, studentId, Ip, ct);
        if (!data.IsSuccess) return Failure(data.Code);
        var d = data.Data.Deserialize<InvitationData>(JsonSerializerOptions.Web);
        if (d?.PassCode is not { } pass) return Failure(ErrorCodes.NotFound);
        if (await InvitationPhotosAsync(d, ct) is not { } found) return Failure(ErrorCodes.StorageUnavailable);
        Response.Headers.CacheControl = "no-store";   // personal data: never kept by the browser or a proxy
        return File(InvitationPdf.Build(d, pass, found, d.ConfirmedAt?.UtcDateTime ?? DateTime.UtcNow), "application/pdf", InvitationPdf.FileName(d.Student));
    }

    /// <summary>[25-12-2026] Change 035 (was inside ConfirmInvitation): every photo the PDF shows (the student's + each family
    /// member's), at once; null when storage can't be read. [25-12-2026] 038: read by the shared PhotosAsync.</summary>
    private Task<Dictionary<string, byte[]>?> InvitationPhotosAsync(InvitationData d, CancellationToken ct) =>
        PhotosAsync(d.Family.Select(f => f.PhotoKey).Prepend(d.Student.PhotoKey), ct);

    /// <summary>[24-12-2026] The photo is checked and stored first (the daily upload limit counts it); refused = removed again.
    /// [25-12-2026] change 038: the shared steps (e-mail code proven first, then the photo, then TNS_SP_Invitations; "family" live update).</summary>
    private Task<IActionResult> SaveFamilyAsync(long studentId, int? memberId, FamilyMemberSaveRequest r, string message, CancellationToken ct) =>
        SavePersonAsync(r, FamilyFolder, CodePurpose.FamilyEmail, ErrorCodes.FamilyEmailCodeInvalid, "family", message,
            (photo, emailHash) => Registry.SaveFamilyAsync(Me, studentId, memberId, r, photo, emailHash, Ip, ct), ct);

    private async Task<PhotoFile?> SavePhotoAsync(StudentSaveRequest r, int perDay, CancellationToken ct) =>
        await Photos.SaveAsync(PhotoFolder, perDay, Me, r.Photo, r.PhotoSmall, ct);

    private async Task<PdfFile?> SavePdfAsync(byte[] pdf, int perDay, CancellationToken ct) =>
        await Photos.SavePdfAsync(SheetFolder, perDay, Me, SheetName, pdf, ct);

    /// <summary>[01-01-2027] Change 056: a student's Aadhaar proof (checked by ProofRules), encrypted in its own folder.</summary>
    private async Task<SecretFile?> SaveProofAsync((byte[] Bytes, string ContentType, string FileName) file, int perDay, CancellationToken ct) =>
        await Photos.SaveSecretAsync(ProofFolder, perDay, Me, file.FileName, file.ContentType, file.Bytes, ct);

    private static T? Stored<T>(Task<T?> task) where T : class => task.IsCompletedSuccessfully ? task.Result : null;

    // [01-01-2027] change 057: Selected changed: the student lists, panels and Selected schools ("students"), the Results, attendance
    // and family drawers ("invitation")
    private void SelectionChanged(JsonElement data)
    {
        Changed("students", data);
        Changed("invitation", data);
    }

    // [01-01-2027] change 057: what TNS_SP_Selection cant-come-data answers (the mails' words; the version names who is told)
    private sealed record CantComeData(string Version, bool Mailed, CantComeStudent Student, InvitationEvent Event, CantComePerson? To, CantComeFamily? FamilyTo, string? ActorName);
    private sealed record CantComeStudent(string Name, string RegisterNo, int Standard, string SchoolCode, string SchoolName);
    private sealed record CantComePerson(string Name, int RoleId);
    private sealed record CantComeFamily(string Name, string Email);
}
