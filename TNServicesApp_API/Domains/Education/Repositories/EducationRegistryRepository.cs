using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using TNServicesApp_API.Common.Data;
using TNServicesApp_API.Common.Http;
using TNServicesApp_API.Common.Mail;   // [27-12-2026] IMailTitleSource
using TNServicesApp_API.Common.Realtime;   // [26-12-2026] IRealtimeNotifier.Changes (kept answers)
using TNServicesApp_API.Common.Security;
using TNServicesApp_API.Common.Storage;
using TNServicesApp_API.Domains.Education.Documents;   // [27-12-2026] InvitationPdf.Ceremony: one way to name a ceremony
using TNServicesApp_API.Domains.Education.Models;

namespace TNServicesApp_API.Domains.Education.Repositories;

public interface IEducationRegistryRepository : IMailTitleSource   // [27-12-2026] + the mails' main title (the current ceremony)
{
    Task<SqlResult<JsonElement>> ListsAsync(CancellationToken ct);
    Task<SqlResult<JsonElement>> ConstituenciesAsync(int actor, CancellationToken ct);
    Task<SqlResult<JsonElement>> SaveConstituencyAsync(int actor, short? constituencyId, ConstituencySaveRequest request, string? ip, CancellationToken ct);
    Task<SqlResult<JsonElement>> SchoolsAsync(int actor, PagedRequest request, CancellationToken ct);
    Task<SqlResult<JsonElement>> SchoolPickerAsync(int actor, string? search, CancellationToken ct);
    Task<SqlResult<JsonElement>> SchoolAsync(int actor, int schoolId, CancellationToken ct);
    Task<SqlResult<JsonElement>> SaveSchoolAsync(int actor, int? schoolId, SchoolSaveRequest request, string? ip, CancellationToken ct);
    Task<SqlResult<JsonElement>> SetSchoolActiveAsync(int actor, int schoolId, bool isActive, string? ip, CancellationToken ct);
    Task<SqlResult<JsonElement>> StudentsAsync(int actor, PagedRequest request, CancellationToken ct);
    Task<SqlResult<JsonElement>> StudentAsync(int actor, long studentId, CancellationToken ct);
    Task<SqlResult<JsonElement>> SaveStudentAsync(int actor, long? studentId, StudentSaveRequest request, PhotoFile? photo, PdfFile? markSheet, SecretFile? aadhaarProof, string? ip, CancellationToken ct);   // [01-01-2027] + the proof (056)
    Task<SqlResult<JsonElement>> ReviewStudentAsync(int actor, long studentId, StudentReviewRequest request, string? ip, CancellationToken ct);   // [26-12-2026] change 041
    Task<SqlResult<JsonElement>> SelectionAsync(string queryType, object input, CancellationToken ct);   // [01-01-2027] change 057: TNS_SP_Selection (next, cant-come-data / cant-come / cant-come-undo, invite-next)
    Task<SqlResult<JsonElement>> DashboardAsync(int actor, CancellationToken ct);
    Task<SqlResult<JsonElement>> SubjectToppersAsync(int actor, int standard, int groupId, int code, PagedRequest request, CancellationToken ct);   // [27-12-2026] change 048
    Task<SqlResult<JsonElement>> ResultsAsync(int actor, int standard, short? constituencyId, CancellationToken ct);   // [24-12-2026] TNS_SP_Results
    Task<SqlResult<JsonElement>> AttendanceAsync(int actor, int standard, CancellationToken ct);   // [25-12-2026] change 032, TNS_SP_Results
    Task<SqlResult<JsonElement>> PastResultsAsync(int actor, short? eventId, int? standard, short? constituencyId, CancellationToken ct);   // [27-12-2026] change 050, TNS_SP_Results
    // [24-12-2026] change 029: the family members who come with a Selected student (TNS_SP_Invitations)
    Task<SqlResult<JsonElement>> FamilyAsync(int actor, long studentId, CancellationToken ct);
    Task<SqlResult<JsonElement>> SaveFamilyAsync(int actor, long studentId, int? memberId, FamilyMemberSaveRequest request, PhotoFile? photo,
                                                 string? emailCodeHash, string? ip, CancellationToken ct);   // [25-12-2026] + the e-mail code (035)
    /// <summary>[25-12-2026] Change 035: the code mail to the family's e-mail + its MailCodes row (TNS_SP_Invitations email-code).</summary>
    Task<SqlResult<JsonElement>> FamilyEmailCodeAsync(int actor, long studentId, string email, int? memberId, string? name, Guid challengeId,
                                                      string codeHash, object mail, string? ip, CancellationToken ct);
    Task<SqlResult<JsonElement>> RemoveFamilyAsync(int actor, long studentId, int memberId, string? ip, CancellationToken ct);
    /// <summary>[25-12-2026] Change 034: everything the final invitation's PDF shows + who gets it (TNS_SP_Invitations confirm-data).</summary>
    Task<SqlResult<JsonElement>> InvitationDataAsync(int actor, long studentId, bool resend, bool onlyOutdated, CancellationToken ct);   // [25-12-2026] + resend (036); [01-01-2027] + onlyOutdated (055)
    /// <summary>[25-12-2026] Change 034: confirm = queue the mail with the PDF and record it (TNS_SP_Invitations confirm).</summary>
    Task<SqlResult<JsonElement>> ConfirmInvitationAsync(int actor, long studentId, string passCode, string? version, object mail, object familyMail,
                                                        bool resend, string? ip, bool onlyOutdated, CancellationToken ct);   // [25-12-2026] + the family's mail (035), resend (036); [01-01-2027] + onlyOutdated (055)
    /// <summary>[25-12-2026] Change 035: a confirmed invitation's PDF data again, for the download (TNS_SP_Invitations pdf-data, audited).</summary>
    Task<SqlResult<JsonElement>> InvitationPdfDataAsync(int actor, long studentId, string? ip, CancellationToken ct);
    // [25-12-2026] change 038: the ceremony staff of a Selected school (TNS_SP_SchoolStaff), the same steps as a student's family
    Task<SqlResult<JsonElement>> SchoolStaffAsync(int actor, int schoolId, CancellationToken ct);
    Task<SqlResult<JsonElement>> SetStaffLoginAsync(int actor, int schoolId, bool coming, string? ip, CancellationToken ct);
    Task<SqlResult<JsonElement>> SaveStaffAsync(int actor, int schoolId, int? memberId, StaffMemberSaveRequest request, PhotoFile? photo,
                                                string? emailCodeHash, string? ip, CancellationToken ct);
    Task<SqlResult<JsonElement>> StaffEmailCodeAsync(int actor, int schoolId, string email, int? memberId, string? name, Guid challengeId,
                                                     string codeHash, object mail, string? ip, CancellationToken ct);
    Task<SqlResult<JsonElement>> RemoveStaffAsync(int actor, int schoolId, int memberId, string? ip, CancellationToken ct);
    // [01-01-2027] change 055: + onlyOutdated (the background "send the updated invitation to everyone": TNS_SP_SchoolStaff refuses any other one)
    Task<SqlResult<JsonElement>> StaffInvitationDataAsync(int actor, int schoolId, bool resend, bool onlyOutdated, CancellationToken ct);
    Task<SqlResult<JsonElement>> ConfirmStaffInvitationAsync(int actor, int schoolId, string passCode, string? version, object mail, object? memberMail,
                                                             bool resend, string? ip, bool onlyOutdated, CancellationToken ct);
    Task<SqlResult<JsonElement>> StaffInvitationPdfDataAsync(int actor, int schoolId, string? ip, CancellationToken ct);
    Task<SqlResult<JsonElement>> StaffAttendanceAsync(int actor, CancellationToken ct);
    Task<SqlResult<JsonElement>> StaffResultsAsync(int actor, CancellationToken ct);   // [26-12-2026] change 040: the Results page's School staff tab
    // [26-12-2026] change 044: live attendance at the ceremony gate (TNS_SP_Attendance); groupKind 1 = a student + family, 2 = a school's staff
    Task<SqlResult<JsonElement>> AttendanceBoardAsync(int actor, CancellationToken ct);
    Task<SqlResult<JsonElement>> AttendancePeopleAsync(int actor, int category, bool present, CancellationToken ct);
    Task<SqlResult<JsonElement>> AttendanceGroupAsync(int actor, int groupKind, int groupId, CancellationToken ct);
    Task<SqlResult<JsonElement>> CheckInAsync(int actor, int groupKind, int groupId, AttendanceCheckRequest request, string? ip, CancellationToken ct);
    Task<SqlResult<JsonElement>> SubjectsAsync(string queryType, object input, CancellationToken ct);     // [21-12-2026] TNS_SP_Subjects
    Task<SqlResult<JsonElement>> SetupListsAsync(string queryType, object input, CancellationToken ct);   // [21-12-2026] TNS_SP_Lists ceremonies + settings
    Task<SqlResult<JsonElement>> NavigationAsync(string queryType, object input, CancellationToken ct);   // [01-01-2027] change 054: TNS_SP_Navigation menus per role
    Task<SqlResult<JsonElement>> CeremonyDataAsync(string queryType, object input, CancellationToken ct);
    Task<SqlResult<JsonElement>> BackupAsync(string queryType, object input, CancellationToken ct);   // [02-01-2027] change 069: TNS_SP_Backup data recovery   // [02-01-2027] change 059: TNS_SP_CeremonyData a closed ceremony's personal data
    Task<SqlResult<JsonElement>> ExportsAsync(string queryType, object input, CancellationToken ct);   // [02-01-2027] change 061: TNS_SP_Exports the download record
}

/// <summary>
/// [20-12-2026] New (change 021). Registration: constituencies, schools, students and the dashboard. Every call goes to a
/// procedure that checks again who may see or change what (dbo.TNS_FN_VisibleSchools: Developer, Super Admin, Admin = all;
/// Coordinator = their constituency; Staff = their school); actor = the signed-in person, never from the browser.
/// The lists (genders, subjects, groups, constituencies...) change rarely: kept here for 10 minutes and dropped at once when
/// a constituency is saved, so the student form never waits for them. The dashboard: kept 60 seconds per person, and
/// a saved student or school starts a new round at once (Round), so nobody sees an old count after a change. Singleton.
/// </summary>
/// [22-12-2026] change 023: a student's Aadhaar number goes to the procedure only as DataCrypto.Aadhaar makes it (never plain).
// [26-12-2026] + realtime: its change count is part of every kept answer (the mail sender's push refreshes Results too)
public sealed class EducationRegistryRepository(IDataAccess db, IMemoryCache cache, DataCrypto crypto, IRealtimeNotifier realtime) : IEducationRegistryRepository
{
    // [02-01-2027] change 060: procedure names without numbers (was TNS_0NN_SP_..., e.g. TNS_010_SP_Lists)
    private const string Lists = "dbo.TNS_SP_Lists";
    private const string SubjectsProc = "dbo.TNS_SP_Subjects";   // [21-12-2026] change 022
    private const string Schools = "dbo.TNS_SP_Schools";
    private const string Students = "dbo.TNS_SP_Students";
    private const string ResultsProc = "dbo.TNS_SP_Results";   // [24-12-2026] change 027
    private const string Invitations = "dbo.TNS_SP_Invitations";   // [24-12-2026] change 029
    private const string Staff = "dbo.TNS_SP_SchoolStaff";         // [25-12-2026] change 038
    private const string AttendanceProc = "dbo.TNS_SP_Attendance";  // [26-12-2026] change 044
    private const string SelectionProc = "dbo.TNS_SP_Selection";   // [01-01-2027] change 057: can't come + the next in rank
    private const string NavigationProc = "dbo.TNS_SP_Navigation";  // [01-01-2027] change 054
    private const string CeremonyDataProc = "dbo.TNS_SP_CeremonyData";   // [02-01-2027] change 059
    private const string ExportsProc = "dbo.TNS_SP_Exports";   // [02-01-2027] change 061: the download record
    private const string BackupProc = "dbo.TNS_SP_Backup";     // [02-01-2027] change 069: data recovery
    private const string ListsKey = "education:lists";
    private int _round;   // goes up with every saved student or school: older dashboards are no longer used

    /// <summary>[27-12-2026] IMailTitleSource: the current ceremony ("Ceremony 2026") as every education mail's main title, from the
    /// kept lists (no extra database read). None (no current ceremony, the lists can't be read): the service heads the mail.</summary>
    public async Task<string?> MailTitleAsync(CancellationToken ct)
    {
        var lists = await ListsAsync(ct);
        return lists.IsSuccess && lists.Data.ValueKind == JsonValueKind.Object && lists.Data.TryGetProperty("event", out var e)
               && e.ValueKind == JsonValueKind.Object && e.TryGetProperty("title", out var t) && e.TryGetProperty("year", out var y)
            ? InvitationPdf.Ceremony(new InvitationEvent(t.GetString() ?? "", y.GetInt32())) : null;
    }

    public async Task<SqlResult<JsonElement>> ListsAsync(CancellationToken ct)
    {
        if (cache.TryGetValue(ListsKey, out SqlResult<JsonElement>? kept)) return kept!;
        var lists = await Run(Lists, "all", new { }, ct);
        if (lists.IsSuccess) cache.Set(ListsKey, lists, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10), Size = 1 });
        return lists;
    }

    public Task<SqlResult<JsonElement>> ConstituenciesAsync(int actor, CancellationToken ct) =>
        Run(Lists, "constituency-list", new { actorUserId = actor }, ct);

    public async Task<SqlResult<JsonElement>> SaveConstituencyAsync(int actor, short? constituencyId, ConstituencySaveRequest r, string? ip, CancellationToken ct)
    {
        var result = await Run(Lists, "constituency-save", new { actorUserId = actor, constituencyId, r.StateId, r.Number, r.Name, r.DistrictId, r.IsActive, ipAddress = ip }, ct);
        if (result.IsSuccess) cache.Remove(ListsKey);   // every form gets the new name at once
        return result;
    }

    public Task<SqlResult<JsonElement>> SchoolsAsync(int actor, PagedRequest r, CancellationToken ct) =>
        Run(Schools, "list", new { actorUserId = actor, r.Page, r.PageSize, r.Search, r.Sort, r.Filters }, ct);

    public Task<SqlResult<JsonElement>> SchoolPickerAsync(int actor, string? search, CancellationToken ct) =>
        Run(Schools, "picker", new { actorUserId = actor, search }, ct);

    public Task<SqlResult<JsonElement>> SchoolAsync(int actor, int schoolId, CancellationToken ct) =>
        Run(Schools, "get", new { actorUserId = actor, schoolId }, ct);

    public Task<SqlResult<JsonElement>> SaveSchoolAsync(int actor, int? schoolId, SchoolSaveRequest r, string? ip, CancellationToken ct) =>
        Changed(Schools, "save", new { actorUserId = actor, schoolId, r.Name, r.Address, r.Pincode, r.ConstituencyId, r.SchoolTypeId, r.Has10th, r.Has12th, r.RowVer, ipAddress = ip }, ct);

    public Task<SqlResult<JsonElement>> SetSchoolActiveAsync(int actor, int schoolId, bool isActive, string? ip, CancellationToken ct) =>
        Changed(Schools, "set-active", new { actorUserId = actor, schoolId, isActive, ipAddress = ip }, ct);

    public Task<SqlResult<JsonElement>> StudentsAsync(int actor, PagedRequest r, CancellationToken ct) =>
        Run(Students, "list", new { actorUserId = actor, r.Page, r.PageSize, r.Search, r.Sort, r.Filters }, ct);

    public Task<SqlResult<JsonElement>> StudentAsync(int actor, long studentId, CancellationToken ct) =>
        Run(Students, "get", new { actorUserId = actor, studentId }, ct);

    /// <summary>studentId null = a new student ("create"); else a correction ("update", with the opened version).</summary>
    public Task<SqlResult<JsonElement>> SaveStudentAsync(int actor, long? studentId, StudentSaveRequest r, PhotoFile? photo, PdfFile? markSheet, SecretFile? aadhaarProof, string? ip, CancellationToken ct)
    {
        var a = crypto.Aadhaar(r.Aadhaar);   // [22-12-2026] change 023 (null = keep the saved number)
        return Changed(Students, studentId is null ? "create" : "update", new
        {
            actorUserId = actor, studentId, r.SchoolId, r.Standard, r.RegisterNo, r.Name, dateOfBirth = r.DateOfBirth.ToString("yyyy-MM-dd"),
            r.GenderId, r.MediumId, r.GroupId, marks = r.Marks.Select(m => new { code = m.Code, mark = m.Mark }), r.HomeAddress, r.HomePincode,
            r.HomeConstituencyId, r.ParentName, r.ParentRelationId, r.ParentPhone, r.Consent, r.RowVer, photo, markSheet, ipAddress = ip,
            r.HomeArea, r.HomeCity, aadhaarEnc = a?.Enc, aadhaarHash = a?.Hash, aadhaarLast4 = a?.Last4,
            aadhaarProof, addressChecked = r.AddressChecked   // [01-01-2027] change 056
        }, ct);
    }

    /// <summary>[26-12-2026] Change 041: approve / reject a Pending registration (TNS_SP_Students review). The ranks change, so older
    /// dashboards and results stop being used (Changed).</summary>
    public Task<SqlResult<JsonElement>> ReviewStudentAsync(int actor, long studentId, StudentReviewRequest r, string? ip, CancellationToken ct) =>
        Changed(Students, "review", new { actorUserId = actor, studentId, approve = r.Approve, reason = r.Reason, rowVer = r.RowVer, ipAddress = ip,
                                          addressChecked = r.AddressChecked }, ct);   // [01-01-2027] + the address check (056)

    // [01-01-2027] change 057: the reads run as they are; a change also refreshes what is kept here (ranks, Selected)
    public Task<SqlResult<JsonElement>> SelectionAsync(string queryType, object input, CancellationToken ct) =>
        queryType is "next" or "cant-come-data" ? Run(SelectionProc, queryType, input, ct) : Changed(SelectionProc, queryType, input, ct);

    public Task<SqlResult<JsonElement>> DashboardAsync(int actor, CancellationToken ct) =>
        KeptAsync($"dashboard:{actor}", () => Run(Students, "dashboard", new { actorUserId = actor }, ct));

    /// <summary>[27-12-2026] Change 048: one subject's whole first 3 places, a page at a time (the dashboard's "View all"; TNS_SP_Students
    /// subject-toppers). Never kept: paged and searched, like the student list.</summary>
    public Task<SqlResult<JsonElement>> SubjectToppersAsync(int actor, int standard, int groupId, int code, PagedRequest r, CancellationToken ct) =>
        Run(Students, "subject-toppers", new { actorUserId = actor, standard, groupId, subjectCode = code, r.Page, r.PageSize, r.Search }, ct);

    /// <summary>[24-12-2026] Change 027, the Results page (TNS_SP_Results works out every rank): kept like the dashboard.</summary>
    public Task<SqlResult<JsonElement>> ResultsAsync(int actor, int standard, short? constituencyId, CancellationToken ct) =>
        KeptAsync($"results:{actor}:{standard}:{constituencyId}",
                  () => Run(ResultsProc, constituencyId is null ? "overview" : "constituency", new { actorUserId = actor, standard, constituencyId }, ct));

    /// <summary>[25-12-2026] Change 032, the ceremony attendance list (the Selected students of every constituency, the
    /// constituency with the highest best total first). Never kept: it counts family members, so it must be exact right
    /// after a family change (that change does not start a new round), and only a few people at the gate read it.</summary>
    public Task<SqlResult<JsonElement>> AttendanceAsync(int actor, int standard, CancellationToken ct) =>
        Run(ResultsProc, "attendance", new { actorUserId = actor, standard }, ct);

    /// <summary>[27-12-2026] Change 050, the Previous ceremonies page (TNS_SP_Results reads a closed ceremony's kept final list): no
    /// eventId = the closed ceremonies; eventId = that ceremony's overview, + constituencyId = its students there. Never kept here:
    /// small seeks into the kept list, and a reopen or a close must show at once.</summary>
    public Task<SqlResult<JsonElement>> PastResultsAsync(int actor, short? eventId, int? standard, short? constituencyId, CancellationToken ct) =>
        Run(ResultsProc, eventId is null ? "ceremonies" : constituencyId is null ? "overview" : "constituency",
            new { actorUserId = actor, eventId, standard, constituencyId }, ct);

    /// <summary>[24-12-2026] Change 029: a Selected student's family list (never kept: one small read, and it must be exact
    /// right after a change). The procedure decides who may see or change it.</summary>
    public Task<SqlResult<JsonElement>> FamilyAsync(int actor, long studentId, CancellationToken ct) =>
        Run(Invitations, "list", new { actorUserId = actor, studentId }, ct);

    /// <summary>[24-12-2026] memberId null = a new family member; the Aadhaar number goes only as DataCrypto makes it.</summary>
    public Task<SqlResult<JsonElement>> SaveFamilyAsync(int actor, long studentId, int? memberId, FamilyMemberSaveRequest r, PhotoFile? photo,
                                                        string? emailCodeHash, string? ip, CancellationToken ct)   // [25-12-2026] + emailCodeHash (035)
    {
        var a = crypto.Aadhaar(r.Aadhaar);   // null = keep the saved number
        return Run(Invitations, "save", new
        {
            actorUserId = actor, studentId, memberId, r.Name, r.RelationId, r.GenderId, r.Phone, r.RowVer, photo, ipAddress = ip,   // [25-12-2026] + GenderId (033)
            aadhaarEnc = a?.Enc, aadhaarHash = a?.Hash, aadhaarLast4 = a?.Last4,
            // [25-12-2026] change 035: always sent (empty = no e-mail on this member); the code only for a new / changed address
            email = r.Email?.Trim().ToLowerInvariant() ?? "", emailChallengeId = r.EmailChallengeId, emailCodeHash
        }, ct);
    }

    public Task<SqlResult<JsonElement>> FamilyEmailCodeAsync(int actor, long studentId, string email, int? memberId, string? name, Guid challengeId,
                                                             string codeHash, object mail, string? ip, CancellationToken ct) =>
        Run(Invitations, "email-code", new { actorUserId = actor, studentId, memberId, email, toName = name, challengeId, codeHash, mail, ipAddress = ip }, ct);

    public Task<SqlResult<JsonElement>> RemoveFamilyAsync(int actor, long studentId, int memberId, string? ip, CancellationToken ct) =>
        Run(Invitations, "remove", new { actorUserId = actor, studentId, memberId, ipAddress = ip }, ct);

    // [25-12-2026] change 034: the final invitation
    public Task<SqlResult<JsonElement>> InvitationDataAsync(int actor, long studentId, bool resend, bool onlyOutdated, CancellationToken ct) =>
        Run(Invitations, "confirm-data", new { actorUserId = actor, studentId, resend, onlyOutdated }, ct);   // [25-12-2026] + resend (036): send it again; [01-01-2027] + onlyOutdated (055)

    public Task<SqlResult<JsonElement>> ConfirmInvitationAsync(int actor, long studentId, string passCode, string? version, object mail, object familyMail,
                                                               bool resend, string? ip, bool onlyOutdated, CancellationToken ct) =>   // [01-01-2027] + onlyOutdated (055)
        Run(Invitations, "confirm", new { actorUserId = actor, studentId, passCode, version, mail, familyMail, resend, onlyOutdated, ipAddress = ip }, ct);   // [25-12-2026] + familyMail (035), resend (036)

    public Task<SqlResult<JsonElement>> InvitationPdfDataAsync(int actor, long studentId, string? ip, CancellationToken ct) =>
        Run(Invitations, "pdf-data", new { actorUserId = actor, studentId, ipAddress = ip }, ct);   // [25-12-2026] change 035

    // [25-12-2026] change 038: a Selected school's ceremony staff (TNS_SP_SchoolStaff). Never kept: small reads that must be exact right after
    // a change; the procedure decides who may see or change the list, and when (as TNS_SP_Invitations for a family)
    public Task<SqlResult<JsonElement>> SchoolStaffAsync(int actor, int schoolId, CancellationToken ct) =>
        Run(Staff, "list", new { actorUserId = actor, schoolId }, ct);

    public Task<SqlResult<JsonElement>> SetStaffLoginAsync(int actor, int schoolId, bool coming, string? ip, CancellationToken ct) =>
        Run(Staff, "login", new { actorUserId = actor, schoolId, coming, ipAddress = ip }, ct);

    /// <summary>memberId null = a new staff member; the Aadhaar number goes only as DataCrypto makes it (as a family member).</summary>
    public Task<SqlResult<JsonElement>> SaveStaffAsync(int actor, int schoolId, int? memberId, StaffMemberSaveRequest r, PhotoFile? photo,
                                                       string? emailCodeHash, string? ip, CancellationToken ct)
    {
        var a = crypto.Aadhaar(r.Aadhaar);   // null = keep the saved number
        return Run(Staff, "save", new
        {
            actorUserId = actor, schoolId, memberId, r.Name, r.DesignationId, r.GenderId, r.Phone, r.RowVer, photo, ipAddress = ip,
            aadhaarEnc = a?.Enc, aadhaarHash = a?.Hash, aadhaarLast4 = a?.Last4,
            email = r.Email?.Trim().ToLowerInvariant() ?? "", emailChallengeId = r.EmailChallengeId, emailCodeHash   // empty = no e-mail on this member
        }, ct);
    }

    public Task<SqlResult<JsonElement>> StaffEmailCodeAsync(int actor, int schoolId, string email, int? memberId, string? name, Guid challengeId,
                                                            string codeHash, object mail, string? ip, CancellationToken ct) =>
        Run(Staff, "email-code", new { actorUserId = actor, schoolId, memberId, email, toName = name, challengeId, codeHash, mail, ipAddress = ip }, ct);

    public Task<SqlResult<JsonElement>> RemoveStaffAsync(int actor, int schoolId, int memberId, string? ip, CancellationToken ct) =>
        Run(Staff, "remove", new { actorUserId = actor, schoolId, memberId, ipAddress = ip }, ct);

    public Task<SqlResult<JsonElement>> StaffInvitationDataAsync(int actor, int schoolId, bool resend, bool onlyOutdated, CancellationToken ct) =>   // [01-01-2027] + onlyOutdated (055)
        Run(Staff, "confirm-data", new { actorUserId = actor, schoolId, resend, onlyOutdated }, ct);

    /// <summary>memberMail null = only the Staff login comes (no new member, so no member's copy).</summary>
    public Task<SqlResult<JsonElement>> ConfirmStaffInvitationAsync(int actor, int schoolId, string passCode, string? version, object mail, object? memberMail,
                                                                    bool resend, string? ip, bool onlyOutdated, CancellationToken ct) =>   // [01-01-2027] + onlyOutdated (055)
        Run(Staff, "confirm", new { actorUserId = actor, schoolId, passCode, version, mail, memberMail, resend, onlyOutdated, ipAddress = ip }, ct);

    public Task<SqlResult<JsonElement>> StaffInvitationPdfDataAsync(int actor, int schoolId, string? ip, CancellationToken ct) =>
        Run(Staff, "pdf-data", new { actorUserId = actor, schoolId, ipAddress = ip }, ct);

    /// <summary>The Selected schools of the current ceremony with the staff coming (the gate); never kept, as the student list.</summary>
    public Task<SqlResult<JsonElement>> StaffAttendanceAsync(int actor, CancellationToken ct) =>
        Run(Staff, "attendance", new { actorUserId = actor }, ct);

    /// <summary>[26-12-2026] Change 040: the Results page's School staff tab - the Selected schools the person may see, grouped by
    /// constituency, with their staff invitation. Never kept (as attendance): a sent mail must show at once.</summary>
    public Task<SqlResult<JsonElement>> StaffResultsAsync(int actor, CancellationToken ct) =>
        Run(Staff, "results", new { actorUserId = actor }, ct);

    /// <summary>[26-12-2026] Change 044, the gate: the board (people present / expected per 10th, 12th, staff), one category's people
    /// checked in or not, one group's ticks and its version, and a save. Never kept: several gate officers tick at the same time and
    /// every page must show the newest ticks the moment it is told (the "attendance" push).</summary>
    public Task<SqlResult<JsonElement>> AttendanceBoardAsync(int actor, CancellationToken ct) =>
        Run(AttendanceProc, "dashboard", new { actorUserId = actor }, ct);

    public Task<SqlResult<JsonElement>> AttendancePeopleAsync(int actor, int category, bool present, CancellationToken ct) =>
        Run(AttendanceProc, "people", new { actorUserId = actor, category, present }, ct);

    public Task<SqlResult<JsonElement>> AttendanceGroupAsync(int actor, int groupKind, int groupId, CancellationToken ct) =>
        Run(AttendanceProc, "group", new { actorUserId = actor, groupKind, groupId }, ct);

    public Task<SqlResult<JsonElement>> CheckInAsync(int actor, int groupKind, int groupId, AttendanceCheckRequest request, string? ip, CancellationToken ct) =>
        Run(AttendanceProc, "check", new
        {
            actorUserId = actor, groupKind, groupId, token = request.Token, ipAddress = ip,
            people = request.People.Select(p => new { kind = p.Kind, id = p.Id, present = p.Present })
        }, ct);

    /// <summary>[24-12-2026] One way to keep an answer: 60 seconds per person and round; a saved student, school or ceremony
    /// rule starts a new round at once (Round), so nobody sees an old count or rank after a change.</summary>
    private async Task<SqlResult<JsonElement>> KeptAsync(string what, Func<Task<SqlResult<JsonElement>>> load)
    {
        // [26-12-2026] + the live change count: a sent invitation mail (pushed by the mail sender, outside this class) used to
        // leave Results kept for up to 60 s - "Sending..." and the old confirmed counts after the page was told to refresh
        var key = $"education:{what}:{Volatile.Read(ref _round)}:{realtime.Changes}";
        if (cache.TryGetValue(key, out SqlResult<JsonElement>? kept)) return kept!;
        var answer = await load();
        if (answer.IsSuccess) cache.Set(key, answer, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(60), Size = 1 });
        return answer;
    }

    public Task<SqlResult<JsonElement>> SubjectsAsync(string queryType, object input, CancellationToken ct) => Setup(SubjectsProc, queryType, input, ct);
    public Task<SqlResult<JsonElement>> SetupListsAsync(string queryType, object input, CancellationToken ct) => Setup(Lists, queryType, input, ct);
    public Task<SqlResult<JsonElement>> NavigationAsync(string queryType, object input, CancellationToken ct) => Run(NavigationProc, queryType, input, ct);
    // [02-01-2027] change 061: one audit row per file (nothing kept here)
    public Task<SqlResult<JsonElement>> ExportsAsync(string queryType, object input, CancellationToken ct) => Run(ExportsProc, queryType, input, ct);
    // [02-01-2027] change 069: data recovery (status / switch for the Developer, plan / run for BackupWorker; nothing kept here)
    public Task<SqlResult<JsonElement>> BackupAsync(string queryType, object input, CancellationToken ct) => Run(BackupProc, queryType, input, ct);
    // [02-01-2027] change 059: a start and each step of the deletion change the ceremony list and the counts (the kept lists go)
    public Task<SqlResult<JsonElement>> CeremonyDataAsync(string queryType, object input, CancellationToken ct) =>
        queryType is "purge-start" or "purge-step" ? Setup(CeremonyDataProc, queryType, input, ct) : Run(CeremonyDataProc, queryType, input, ct);   // [01-01-2027] change 054 (nothing kept here: NavigationAccess keeps the switches)

    /// <summary>[21-12-2026] Subjects, ceremonies, settings: a saved change drops the kept lists (every form, the upload limit and the
    /// current ceremony use it at once) and every dashboard is worked out again.</summary>
    private async Task<SqlResult<JsonElement>> Setup(string procedure, string queryType, object input, CancellationToken ct)
    {
        var result = await Run(procedure, queryType, input, ct);
        if (result.IsSuccess && queryType is not ("list" or "event-list" or "settings" or "event-rules-check" or "event-status-check" or "invitations-outdated"))   // [24-12-2026] + the check; [26-12-2026] + the status check (046); [01-01-2027] + the out-of-date invitations (055: a read)
        {
            cache.Remove(ListsKey);
            Interlocked.Increment(ref _round);
        }
        return result;
    }

    /// <summary>A change: when it is saved, every dashboard is worked out again on its next opening.</summary>
    private async Task<SqlResult<JsonElement>> Changed(string procedure, string queryType, object input, CancellationToken ct)
    {
        var result = await Run(procedure, queryType, input, ct);
        if (result.IsSuccess) Interlocked.Increment(ref _round);
        return result;
    }

    private Task<SqlResult<JsonElement>> Run(string procedure, string queryType, object input, CancellationToken ct) =>
        db.ExecuteAsync<JsonElement>(DomainCodes.Education, procedure, queryType, input, ct);
}
