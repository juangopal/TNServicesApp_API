using System.Text.Json;
using TNServicesApp_API.Common.Auth;
using TNServicesApp_API.Common.Data;
using TNServicesApp_API.Common.Http;
using TNServicesApp_API.Common.Mail;
using TNServicesApp_API.Common.Realtime;
using TNServicesApp_API.Common.Security;
using TNServicesApp_API.Common.Storage;
using TNServicesApp_API.Domains.Education.Documents;
using TNServicesApp_API.Domains.Education.Models;
using TNServicesApp_API.Domains.Education.Repositories;

namespace TNServicesApp_API.Domains.Education;

/// <summary>
/// [01-01-2027] New (change 055; owner: "yes" to a button that sends the updated invitation to everyone once the ceremony's date,
/// reporting time or venue change). Sending a final invitation, written once (the steps were inside the two invitation controllers,
/// unchanged here): TNS_SP_Invitations / TNS_SP_SchoolStaff confirm-data says what the PDF shows and to whom, the PDF is made with every photo (or nothing
/// is sent: the gate checks faces), the mails are packed and confirm records them in one step, only if nothing changed meanwhile.
/// Used by Confirm / Send again (EducationStudentsController, EducationSchoolStaffController) and by the background "send the updated
/// invitation to everyone" (StartUpdateAsync, Settings > Ceremonies, Developer / Super Admin): one at a time for the whole API, the
/// invitations that went at or before the last change of the details (TNS_SP_Lists invitations-outdated) sent again one after another
/// (onlyOutdated: TNS_SP_Invitations / TNS_SP_SchoolStaff refuse any other one; not counted toward the daily limit), then one live update and a message
/// to the person who started it. No polling: the page hears the end (notification "invitations-updated").
/// </summary>
public sealed class InvitationSender(IEducationRegistryRepository registry, PhotoStore photos, MailOutbox outbox, MailHeadings headings,
                                     IRealtimeNotifier realtime, IHostApplicationLifetime lifetime, ILogger<InvitationSender> log)
{
    private int _updating;   // 1 while the background send runs (Interlocked: never two at once)

    /// <summary>The database's answer, and the words for the person who clicked (empty when refused).</summary>
    public sealed record Sent(SqlResult<JsonElement> Result, string Message);

    /// <summary>A Selected student's invitation: the staff / coordinator's mail and the family's, the same PDF and pass code.
    /// (Was EducationStudentsController.SendInvitationAsync: [25-12-2026] 034 / 035 / 036 / 038, [27-12-2026] the heading.)</summary>
    public async Task<Sent> StudentAsync(int actor, string? ip, long studentId, bool again, bool onlyOutdated, CancellationToken ct)
    {
        var data = await registry.InvitationDataAsync(actor, studentId, again, onlyOutdated, ct);
        if (!data.IsSuccess) return Refused(data.Code);
        var d = data.Data.Deserialize<InvitationData>(JsonSerializerOptions.Web);
        if (d?.FamilyTo is not { } home) return Refused(ErrorCodes.NotFound);   // confirm-data always names the family's e-mail
        if (await PhotosAsync(d.Family.Select(f => f.PhotoKey).Prepend(d.Student.PhotoKey), ct) is not { } found) return Refused(ErrorCodes.StorageUnavailable);

        var at = DateTime.UtcNow;
        var family = d.Family.Select(f => new MailPerson(f.Name, f.Gender is null ? f.Relation : $"{f.Relation} · {f.Gender}")).ToArray();
        var ceremony = InvitationPdf.Ceremony(d.Event);
        var place = InvitationPdf.Place(d.Event);   // [01-01-2027] 055: when and where, in both mails
        var school = $"{d.Student.SchoolCode} {d.Student.SchoolName}";
        var role = d.To.RoleId == 4 ? "Coordinator" : "Staff";
        var heading = headings.For(DomainCodes.Education, ceremony);
        var result = await WithPassCodeAsync(d.PassCode, pass =>
        {
            var pdf = InvitationPdf.Build(d, pass, found, at);
            var file = new MailFile(InvitationPdf.FileName(d.Student), (pdf.Length + 1023) / 1024);
            var shown = InvitationPdf.Show(pass);
            var mail = outbox.Pack(EmailTemplates.InvitationConfirmed(heading, d.To.Name, ceremony, d.Student.Name, d.Student.RegisterNo, d.Student.Standard, school,
                                                                      shown, family, new MailPerson(home.Name, AuthService.MaskEmail(home.Email)),
                                                                      d.ActorName, at, file, again, place), pdf, file.Name);
            var familyMail = outbox.Pack(EmailTemplates.InvitationForFamily(heading, home.Name, ceremony, d.Student.Name, d.Student.RegisterNo, d.Student.Standard,
                                                                            school, shown, family, d.To.Name, role, file, again, place), pdf, file.Name);
            return registry.ConfirmInvitationAsync(actor, studentId, pass, d.Version, mail, familyMail, again, ip, onlyOutdated, ct);
        });
        if (!result.IsSuccess) return Refused(result.Code);
        outbox.Wake();   // the mails go out now
        return new Sent(result, again
            ? $"Sending the invitation again to {d.To.Name} and {home.Name}, with the latest details and the same pass code. It shows Invitation confirmed once both mails have gone."
            : $"Sending the invitation to {d.To.Name} and {home.Name}. It shows Invitation confirmed once both mails have gone.");
    }

    /// <summary>A Selected school's staff invitation: the school contact's mail and (with new members) the member's copy.
    /// (Was EducationSchoolStaffController.SendAsync: [25-12-2026] 038, [27-12-2026] the heading.)</summary>
    public async Task<Sent> SchoolAsync(int actor, string? ip, int schoolId, bool again, bool onlyOutdated, CancellationToken ct)
    {
        var data = await registry.StaffInvitationDataAsync(actor, schoolId, again, onlyOutdated, ct);
        if (!data.IsSuccess) return Refused(data.Code);
        if (data.Data.Deserialize<StaffInvitationData>(JsonSerializerOptions.Web) is not { } d) return Refused(ErrorCodes.NotFound);
        if (await PhotosAsync(d.Staff.Select(s => s.PhotoKey), ct) is not { } found) return Refused(ErrorCodes.StorageUnavailable);

        var at = DateTime.UtcNow;
        var staff = d.Staff.Select(s => new MailPerson(s.Name, s.Gender is null ? s.Designation : $"{s.Designation} · {s.Gender}")).ToArray();
        var ceremony = InvitationPdf.Ceremony(d.Event);
        var place = InvitationPdf.Place(d.Event);   // [01-01-2027] 055: when and where, in both mails
        var school = $"{d.School.Code} {d.School.Name}";
        var role = d.To.RoleId == 4 ? "Coordinator" : "Staff";
        var member = d.MemberTo;   // none: only the Staff login comes, so one mail
        var heading = headings.For(DomainCodes.Education, ceremony);
        var result = await WithPassCodeAsync(d.PassCode, pass =>
        {
            var pdf = InvitationPdf.BuildStaff(d, pass, found, at);
            var file = new MailFile(InvitationPdf.FileName(d.School), (pdf.Length + 1023) / 1024);
            var shown = InvitationPdf.Show(pass);
            var mail = outbox.Pack(EmailTemplates.StaffInvitation(heading, d.To.Name, ceremony, school, shown, staff,
                member is null ? null : new MailPerson(member.Name, AuthService.MaskEmail(member.Email)), d.ActorName, at, file, again, place), pdf, file.Name);
            var memberMail = member is null ? null
                : outbox.Pack(EmailTemplates.StaffInvitationForMember(heading, member.Name, ceremony, school, shown, staff, d.To.Name, role, file, again, place), pdf, file.Name);
            return registry.ConfirmStaffInvitationAsync(actor, schoolId, pass, d.Version, mail, memberMail, again, ip, onlyOutdated, ct);
        });
        if (!result.IsSuccess) return Refused(result.Code);
        outbox.Wake();   // the mails go out now
        var to = member is null ? d.To.Name : $"{d.To.Name} and {member.Name}";
        return new Sent(result, again
            ? $"Sending the staff invitation again to {to}, with the latest details and the same pass code. It shows Invitation confirmed once the mails have gone."
            : $"Sending the staff invitation to {to}. It shows Invitation confirmed once the mails have gone.");
    }

    /// <summary>[01-01-2027] Change 055: starts "send the updated invitation to everyone". Answers how many will go (the send runs on
    /// in the background), or why not: INVITATIONS_UPDATING (already running), INVITATION_UP_TO_DATE (none out of date), or what
    /// TNS_SP_Lists refused (FORBIDDEN, CEREMONY_NOT_LIVE).</summary>
    public async Task<(string? Code, int Count)> StartUpdateAsync(int actor, string? ip, CancellationToken ct)
    {
        if (Interlocked.CompareExchange(ref _updating, 1, 0) != 0) return (ErrorCodes.InvitationsUpdating, 0);
        try
        {
            var list = await registry.SetupListsAsync("invitations-outdated", new { actorUserId = actor }, ct);
            if (!list.IsSuccess) { Volatile.Write(ref _updating, 0); return (list.Code, 0); }
            long[] students = Ids(list.Data, "students"), schools = Ids(list.Data, "schools");
            if (students.Length + schools.Length == 0) { Volatile.Write(ref _updating, 0); return (ErrorCodes.InvitationUpToDate, 0); }
            _ = Task.Run(() => UpdateAllAsync(actor, ip, students, schools), CancellationToken.None);   // frees _updating at its end
            return (null, students.Length + schools.Length);
        }
        catch
        {
            Volatile.Write(ref _updating, 0);
            throw;
        }
    }

    /// <summary>One after another (gentle on the mail service and storage); a refused or failed one is skipped and stays counted in
    /// Settings, so it can be sent later. Stops when the API stops.</summary>
    private async Task UpdateAllAsync(int actor, string? ip, long[] students, long[] schools)
    {
        var ct = lifetime.ApplicationStopping;
        int sent = 0, skipped = 0;
        try
        {
            foreach (var id in students)
                if (!ct.IsCancellationRequested) Count(await Try(() => StudentAsync(actor, ip, id, again: true, onlyOutdated: true, ct)));
            foreach (var id in schools)
                if (!ct.IsCancellationRequested) Count(await Try(() => SchoolAsync(actor, ip, (int)id, again: true, onlyOutdated: true, ct)));
            log.LogInformation("Updated invitations: {Sent} sent again, {Skipped} skipped, started by user {Actor}", sent, skipped, actor);
        }
        finally
        {
            Volatile.Write(ref _updating, 0);
            if (!ct.IsCancellationRequested)
            {
                // one live update for every open page (each send above skipped its own), then the message to the person who started it
                _ = realtime.ChangedAsync(DomainCodes.Education, new ChangedMessage("invitation"));
                _ = realtime.ChangedAsync(DomainCodes.Education, new ChangedMessage("staff"));
                var body = $"{sent} {(sent == 1 ? "invitation is" : "invitations are")} going out again with the new ceremony details."
                         + (skipped == 0 ? "" : $" {skipped} could not be sent just now: they stay counted in Settings, so you can send them later.");
                _ = realtime.NotifyUserAsync(DomainCodes.Education, actor.ToString(System.Globalization.CultureInfo.InvariantCulture),
                                             new NotificationMessage("invitations-updated", "Updated invitations sent", body, DateTime.UtcNow));
            }
        }

        void Count(bool ok) { if (ok) sent++; else skipped++; }

        async Task<bool> Try(Func<Task<Sent>> send)
        {
            try { return (await send()).Result.IsSuccess; }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogWarning(ex, "An updated invitation could not be sent");
                return false;
            }
        }
    }

    /// <summary>[25-12-2026] Change 034 (moved here from CeremonyControllerBase, 055): a new random pass code, tried up to 3 times when
    /// it is taken (PASS_CODE_TAKEN, dbo.PassCodes); a send again or a mail that could not be sent keeps the stored one.</summary>
    private static async Task<SqlResult<JsonElement>> WithPassCodeAsync(string? stored, Func<string, Task<SqlResult<JsonElement>>> send)
    {
        for (var attempt = 1; ; attempt++)
        {
            var result = await send(stored ?? InvitationPdf.NewPassCode());
            if (result.Code != ErrorCodes.PassCodeTaken || stored is not null || attempt >= 3) return result;
        }
    }

    private Task<Dictionary<string, byte[]>?> PhotosAsync(IEnumerable<string?> keys, CancellationToken ct) => PhotosAsync(photos, keys, ct);

    /// <summary>[25-12-2026] Change 035 (moved here from CeremonyControllerBase, 055; the PDF downloads use it too): every photo the
    /// PDF shows, read at once; null when storage can't be read (one missing photo stops it: the gate checks faces).</summary>
    public static async Task<Dictionary<string, byte[]>?> PhotosAsync(PhotoStore photos, IEnumerable<string?> keys, CancellationToken ct)
    {
        try { return (await Task.WhenAll(keys.OfType<string>().Distinct().Select(async k => (k, bytes: await photos.OpenAsync(k, ct))))).ToDictionary(p => p.k, p => p.bytes); }
        catch (StorageException) { return null; }
    }

    private static Sent Refused(string code) => new(SqlResult<JsonElement>.Failed(code), "");

    private static long[] Ids(JsonElement data, string name) =>
        data.ValueKind == JsonValueKind.Object && data.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array
            ? a.EnumerateArray().Select(e => e.GetInt64()).ToArray() : [];
}
