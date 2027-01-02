using System.Globalization;   // [24-12-2026] change 027
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;   // [02-01-2027] change 059: the approval letter is an upload
using TNServicesApp_API.Common.Auth;   // [24-12-2026] change 027: the ceremony-rules code
using TNServicesApp_API.Common.Data;
using TNServicesApp_API.Common.Http;
using TNServicesApp_API.Common.Mail;   // [24-12-2026] change 027
using TNServicesApp_API.Common.Realtime;
using TNServicesApp_API.Common.Security;
using TNServicesApp_API.Common.Storage;   // [02-01-2027] change 059: the approval letter (PdfRules, PhotoStore)
using TNServicesApp_API.Domains.Education.Documents;   // [27-12-2026] InvitationPdf.Ceremony: one way to name a ceremony
using TNServicesApp_API.Domains.Education.Models;
using TNServicesApp_API.Domains.Education.Repositories;

namespace TNServicesApp_API.Domains.Education.Controllers;

/// <summary>
/// [21-12-2026] New (change 022). Setup data; the procedures check the role again.
///   GET    /api/education/subjects                       subjects + 12th groups   (Developer, Super Admin, Admin, Coordinator)
///   POST   /api/education/subjects                       add / change a subject (oldCode = the code it had)
///   DELETE /api/education/subjects/{standard}/{code}     remove (only when nobody uses it)
///   POST   /api/education/subjects/groups                add / change a 12th group;  DELETE /api/education/subjects/groups/{id}
///   GET    /api/education/ceremonies, POST /api/education/ceremonies        (Developer, Super Admin)
///   GET    /api/education/settings,   PUT  /api/education/settings/{key}    (Developer; Super Admin: the upload limit only)
///   POST   /api/education/settings/codes-reset                               ([24-12-2026] change 026, Developer only)
///   GET    /api/education/settings/code-limits, PUT .../code-limits          ([02-01-2027] change 066: the numbers of each kind of
///          mailed code; Developer only, no mailed code)
///   POST   /api/education/ceremonies/{id}/rules/code, PUT .../rules          ([24-12-2026] change 027: results by + invitations,
///          with a mailed code; Developer, Super Admin)
///   POST   /api/education/ceremonies/{id}/status/code, PUT .../status        ([26-12-2026] change 046: start, close or reopen a
///          ceremony, with a mailed code; Developer, Super Admin)
///   GET    /api/education/settings/sign-ins, POST .../sign-ins/code, POST .../sign-ins/clear   ([27-12-2026] change 051: delete the
///          sign-in history of every account, with a mailed code; Developer only)
///   GET    /api/education/settings/role-limits, POST .../role-limits/code, PUT .../role-limits   ([27-12-2026] change 052: the most
///          switched-on accounts per role, with a mailed code; Developer only; pushed as "roles")
///   POST   /api/education/ceremonies/invitations/update   ([01-01-2027] change 055: send the updated invitation to everyone sent
///          before the ceremony's date, reporting time or venue last changed; in the background; Developer, Super Admin)
///   GET    /api/education/ceremonies/{id}/personal-data, POST .../personal-data/code, POST .../personal-data   ([02-01-2027]
///          change 059: delete a closed ceremony's personal data with a mailed code and the signed approval letter; only the
///          ranking is kept; the deletion runs in the background (CeremonyDataWorker); Developer, Super Admin)
///   GET    /api/education/settings/backup, PUT .../backup   ([02-01-2027] change 069: data recovery's status, on / off; the backups
///          are made by BackupWorker; Developer only, no mailed code; pushed as "backup" after each backup)
/// A saved change is pushed quietly ("lists"): open forms and pages load the new lists.
/// </summary>
[Route("api/education")]
[Authorize]
[DomainAccess(DomainCodes.Education)]
// [24-12-2026] change 027: + auth, outbox, mailMonitor, crypto (the ceremony-rules code, made like a sign-in code)
public sealed class EducationSetupController(IEducationRegistryRepository registry, IRealtimeNotifier realtime, AuthStore auth,
                                             MailOutbox outbox, MailHeadings headings, MailMonitor mailMonitor, DataCrypto crypto,   // [27-12-2026] + headings
                                             InvitationSender sender,   // [01-01-2027] change 055: the background send of updated invitations
                                             PhotoStore photos, CeremonyDataWorker purger,   // [02-01-2027] change 059: the approval letter; the deletion
                                             BackupWorker backups)   // [02-01-2027] change 069: data recovery
    : ApiControllerBase
{
    private int Me => User.GetAccountId() ?? 0;
    private string? Ip => ClientInfo.GetIp(HttpContext);

    [HttpGet("subjects")]
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin, Roles.Admin, Roles.Coordinator)]
    public async Task<IActionResult> Subjects(CancellationToken ct) => FromSql(await registry.SubjectsAsync("list", new { actorUserId = Me }, ct));

    [HttpPost("subjects")]
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin, Roles.Admin, Roles.Coordinator)]
    public async Task<IActionResult> SaveSubject([FromBody] SubjectSaveRequest r, CancellationToken ct) =>
        await Changed(await registry.SubjectsAsync("save", new { actorUserId = Me, r.Standard, r.Code, r.OldCode, r.Name, r.Kind, r.IsActive, ipAddress = Ip }, ct),
                      r.OldCode is null ? "Subject added." : "Saved.");

    [HttpDelete("subjects/{standard:int}/{code:int}")]
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin, Roles.Admin, Roles.Coordinator)]
    public async Task<IActionResult> RemoveSubject(int standard, int code, CancellationToken ct) =>
        await Changed(await registry.SubjectsAsync("remove", new { actorUserId = Me, standard, code, ipAddress = Ip }, ct), "Subject removed.");

    [HttpPost("subjects/groups")]
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin, Roles.Admin, Roles.Coordinator)]
    public async Task<IActionResult> SaveGroup([FromBody] GroupSaveRequest r, CancellationToken ct) =>
        await Changed(await registry.SubjectsAsync("group-save", new { actorUserId = Me, r.GroupId, r.Name, subjects = r.Subjects, ipAddress = Ip }, ct),
                      r.GroupId is null ? "Group added." : "Saved.");

    [HttpDelete("subjects/groups/{groupId:int}")]
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin, Roles.Admin, Roles.Coordinator)]
    public async Task<IActionResult> RemoveGroup(int groupId, CancellationToken ct) =>
        await Changed(await registry.SubjectsAsync("group-remove", new { actorUserId = Me, groupId, ipAddress = Ip }, ct), "Group removed.");

    [HttpGet("ceremonies")]
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin)]
    public async Task<IActionResult> Ceremonies(CancellationToken ct) => FromSql(await registry.SetupListsAsync("event-list", new { actorUserId = Me }, ct));

    [HttpPost("ceremonies")]
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin)]
    public async Task<IActionResult> SaveCeremony([FromBody] CeremonySaveRequest r, CancellationToken ct) =>
        await Changed(await registry.SetupListsAsync("event-save", new { actorUserId = Me, r.EventId, r.Year, r.Title, r.RegistrationOpen,   // [26-12-2026] - IsCurrent (046: only Start makes one current)
                                                                    r.RankingOption, details = r.Details, ipAddress = Ip }, ct),   // [24-12-2026] + option (new ceremony); [01-01-2027] + when and where (055)
                      r.EventId is null ? "Ceremony added." : "Saved.");

    /// <summary>[01-01-2027] Change 055 (owner: "yes" to a button that sends the updated invitation to everyone): every invitation
    /// that went at or before the last change of the ceremony's date, reporting time, venue or title is sent again with the new
    /// details, the same pass code, one after another in the background (InvitationSender: not counted toward the daily limit,
    /// one at a time for the whole API). Answers at once with how many; the person who clicked gets a message at the end.</summary>
    [HttpPost("ceremonies/invitations/update")]
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin)]
    public async Task<IActionResult> UpdateInvitations(CancellationToken ct)
    {
        var (code, count) = await sender.StartUpdateAsync(Me, Ip, ct);
        return code is not null ? Failure(code)
            : Success(new { count }, $"Sending {count} updated {(count == 1 ? "invitation" : "invitations")} one after another. You'll get a message here when they have all gone.");
    }

    [HttpGet("settings")]
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin)]
    public async Task<IActionResult> Settings(CancellationToken ct) => FromSql(await registry.SetupListsAsync("settings", new { actorUserId = Me }, ct));

    [HttpPut("settings/{key}")]
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin)]
    public async Task<IActionResult> SaveSetting(string key, [FromBody] SettingSaveRequest r, CancellationToken ct)
    {
        var result = await registry.SetupListsAsync("setting-save", new { actorUserId = Me, key, value = r.Value.ToString(), ipAddress = Ip }, ct);
        if (result.IsSuccess && key == "BackupLogMinutes") backups.Wake();   // [02-01-2027] change 069: the next log backup follows the new minutes
        return await Changed(result, "Saved.");
    }

    /// <summary>[02-01-2027] Change 069 (owner: "also show that back up(data recovery process is on) functionality is being started in
    /// the settings page of dev only"): data recovery's status - on / off, the minutes between log backups, the recovery model, the
    /// backup folder, who switched it and when, the last full / log backup, a backup that didn't work. Developer only, here and in
    /// TNS_SP_Backup. After each backup it is pushed as "backup": the open page loads it again, no page asks over and over.</summary>
    [HttpGet("settings/backup")]
    [PermissionAccess(Roles.Developer)]
    public async Task<IActionResult> Backup(CancellationToken ct) => FromSql(await registry.BackupAsync("status", new { actorUserId = Me }, ct));

    /// <summary>[02-01-2027] Change 069: data recovery on (FULL recovery; the first full backup starts at once) or off (SIMPLE: no
    /// backups are made). Developer only, no mailed code, like the other numbers; audited backup.on / backup.off. BackupWorker plans
    /// again at once.</summary>
    [HttpPut("settings/backup")]
    [PermissionAccess(Roles.Developer)]
    public async Task<IActionResult> SwitchBackup([FromBody] BackupSwitchRequest r, CancellationToken ct)
    {
        var result = await registry.BackupAsync("switch", new { actorUserId = Me, on = r.On, ipAddress = Ip }, ct);
        if (!result.IsSuccess) return FromSql(result);
        backups.Wake();
        // [02-01-2027] no By: a push marked with the sender is skipped by ALL of that person's tabs (registryApi mine()), and only the
        // Developer sees this card, so the Developer's other open tabs must get it too (the saving tab just asks once more)
        await realtime.ChangedAsync(DomainCodes.Education, new ChangedMessage("backup"));
        return FromSql(result, r.On == true ? "Data recovery is on. The first full backup starts now." : "Data recovery is off. No more backups are made.");
    }

    /// <summary>[24-12-2026] Change 026 (owner: "codes sent limit control through UI"): the hourly sign-in code count starts again
    /// for everyone (codes made before now stop counting; nothing is deleted). Developer only, here and in TNS_SP_Lists; audited.</summary>
    [HttpPost("settings/codes-reset")]
    [PermissionAccess(Roles.Developer)]
    public async Task<IActionResult> ResetCodes(CancellationToken ct) =>
        await Changed(await registry.SetupListsAsync("codes-reset", new { actorUserId = Me, ipAddress = Ip }, ct), "The hourly code count starts again now.");

    /// <summary>[02-01-2027] Change 066 (owner: "all the levels of code must be configured cleanly to increase and decrease the options
    /// through settings page"): each kind of mailed code (sign-in, new password, ceremony changes, Settings changes, family e-mail,
    /// staff e-mail) with its codes an hour, minutes a code works and wrong tries (dbo.CodeLimits). Developer only, here and in
    /// TNS_SP_Lists.</summary>
    [HttpGet("settings/code-limits")]
    [PermissionAccess(Roles.Developer)]
    public async Task<IActionResult> CodeLimits(CancellationToken ct) => FromSql(await registry.SetupListsAsync("code-limits", new { actorUserId = Me }, ct));

    /// <summary>[02-01-2027] Change 066: the kinds whose numbers change, saved at once (owner: "for this process no need code
    /// verification before applying changes"); TNS_SP_Lists checks the ranges again and audits each kind (code-limit.changed). New
    /// codes follow them at once; pushed as "lists" (open Settings pages load them).</summary>
    [HttpPut("settings/code-limits")]
    [PermissionAccess(Roles.Developer)]
    public async Task<IActionResult> SaveCodeLimits([FromBody] CodeLimitsRequest r, CancellationToken ct) =>
        await Changed(await registry.SetupListsAsync("code-limits-save", new { actorUserId = Me, kinds = r.Kinds, ipAddress = Ip }, ct),
                      "Saved. New codes follow these numbers at once.");

    /// <summary>[27-12-2026] Change 051 (owner: "need to delete all the "Your sign-ins" history data of all the users to clear the storage place whenever needed ... before it does work need to verify users through passcode as usual"): what a delete of the sign-in history ("Your sign-ins", every
    /// account) would remove and keep, and the last delete. Developer only, here and in TNS_SP_Lists.</summary>
    [HttpGet("settings/sign-ins")]
    [PermissionAccess(Roles.Developer)]
    public async Task<IActionResult> SignIns(CancellationToken ct) =>
        FromSql(await registry.SetupListsAsync("signins-summary", new { actorUserId = Me }, ct));

    /// <summary>[27-12-2026] Change 051, step 1: something to delete (SIGNINS_NONE), then a 6-digit code for exactly this step is
    /// mailed to the Developer, as the ceremony codes.</summary>
    [HttpPost("settings/sign-ins/code")]
    [PermissionAccess(Roles.Developer)]
    public async Task<IActionResult> SignInsCode(CancellationToken ct)
    {
        var check = await registry.SetupListsAsync("signins-summary", new { actorUserId = Me }, ct);
        if (!check.IsSuccess) return FromSql(check);
        var signIns = check.Data.ValueKind == JsonValueKind.Object && check.Data.TryGetProperty("signIns", out var n) ? n.GetInt32() : 0;
        if (signIns == 0) return Failure(ErrorCodes.SignInsNone);
        if (!await mailMonitor.CanSendAsync()) return Failure(ErrorCodes.MailUnavailable);   // no code that can't arrive
        var me = await auth.FindByIdAsync(DomainCodes.Education, Me, withHash: false, ct);
        if (me.Data is not { } a) return Failure(me.IsSuccess ? ErrorCodes.NotFound : me.Code);
        var minutes = (await auth.CodeRulesAsync(DomainCodes.Education, ct)).Data?.Minutes ?? 10;
        var challengeId = Guid.NewGuid();
        var code = AuthService.NewCode();
        var mail = outbox.Pack(EmailTemplates.SignInsClearCode(await headings.ForAsync(DomainCodes.Education, ct), a.Name, code, minutes, signIns));
        var created = await auth.CreateSettingsCodeAsync(DomainCodes.Education, Me, challengeId, crypto.CodeHash(challengeId, code), mail,
                                                         SignInsClearStep, Ip, ct);   // TNS_SP_Lists compares it
        if (!created.IsSuccess) return Failure(created.Code == ErrorCodes.RateLimited ? ErrorCodes.CodeLimit : created.Code);
        outbox.Wake();   // the code goes out now
        return Success(new { challengeId, minutes = created.Data?.Minutes ?? minutes, maxTries = created.Data?.MaxTries }, "We've e-mailed you a 6-digit code.");
    }

    /// <summary>[27-12-2026] Change 051, step 2: the mailed code, then TNS_SP_Lists signins-clear uses it up and deletes every ENDED sign-in
    /// (in use and today's stay; audited). Every open "Your sign-ins" list of everyone loads again ("signins").</summary>
    [HttpPost("settings/sign-ins/clear")]
    [PermissionAccess(Roles.Developer)]
    public async Task<IActionResult> ClearSignIns([FromBody] SettingsCodeRequest r, CancellationToken ct)
    {
        var challengeId = r.ChallengeId!.Value;
        var check = await auth.CheckCodeAsync(DomainCodes.Education, challengeId, crypto.CodeHash(challengeId, r.Code), ct);
        if (!check.IsSuccess)
            return Failure(check.Code, check.Code == ErrorCodes.CodeWrong ? ErrorCodes.CodeWrongMessage(check.Data?.TriesLeft) : null);
        if (check.Data is not { } c || c.UserId != Me || c.Purpose != CodePurpose.Settings) return Failure(ErrorCodes.CodeInvalid);   // mine, for this
        var result = await registry.SetupListsAsync("signins-clear", new { actorUserId = Me, challengeId, ipAddress = Ip }, ct);
        if (!result.IsSuccess) return FromSql(result);
        await realtime.ChangedAsync(DomainCodes.Education, new ChangedMessage("signins", By: Me));
        var gone = result.Data.ValueKind == JsonValueKind.Object && result.Data.TryGetProperty("signIns", out var g) ? g.GetInt32() : 0;
        return FromSql(result, string.Create(CultureInfo.InvariantCulture,
            $"{gone:N0} sign-in{(gone == 1 ? "" : "s")} deleted. Sign-ins still in use and today's are kept."));
    }

    /// <summary>[27-12-2026] Change 051: the one step a 'settings' code is for (TNS_SP_Auth and TNS_SP_Lists check it).</summary>
    private const string SignInsClearStep = "signins-clear";

    /// <summary>[27-12-2026] Change 052 (owner: "Aim is to control the each roles count to max through settings page ... This configuration will be controlled by Developer account only"): the most switched-on accounts per role, how many are
    /// switched on now (Coordinators: the most in one constituency) and the last change. Developer only, here and in TNS_SP_Lists.</summary>
    [HttpGet("settings/role-limits")]
    [PermissionAccess(Roles.Developer)]
    public async Task<IActionResult> RoleLimits(CancellationToken ct) =>
        FromSql(await registry.SetupListsAsync("role-limits", new { actorUserId = Me }, ct));

    /// <summary>[27-12-2026] Change 052, step 1: TNS_SP_Lists checks the numbers first (nothing to change, ROLE_LIMIT_BELOW), so no
    /// code is mailed for a change that would be refused; then a 6-digit code for exactly these numbers goes to the Developer.</summary>
    [HttpPost("settings/role-limits/code")]
    [PermissionAccess(Roles.Developer)]
    public async Task<IActionResult> RoleLimitsCode([FromBody] RoleLimitsRequest r, CancellationToken ct)
    {
        var check = await registry.SetupListsAsync("role-limits-check", Limits(r), ct);
        if (!check.IsSuccess) return FromSql(check);
        var now = await registry.SetupListsAsync("role-limits", new { actorUserId = Me }, ct);   // the saved numbers: the mail says from -> to
        if (!now.IsSuccess) return FromSql(now);
        if (!await mailMonitor.CanSendAsync()) return Failure(ErrorCodes.MailUnavailable);   // no code that can't arrive
        var me = await auth.FindByIdAsync(DomainCodes.Education, Me, withHash: false, ct);
        if (me.Data is not { } a) return Failure(me.IsSuccess ? ErrorCodes.NotFound : me.Code);
        var minutes = (await auth.CodeRulesAsync(DomainCodes.Education, ct)).Data?.Minutes ?? 10;
        var challengeId = Guid.NewGuid();
        var code = AuthService.NewCode();
        var mail = outbox.Pack(EmailTemplates.RoleLimitsCode(await headings.ForAsync(DomainCodes.Education, ct), a.Name, code, minutes, LimitsChange(now.Data, r)));
        var created = await auth.CreateSettingsCodeAsync(DomainCodes.Education, Me, challengeId, crypto.CodeHash(challengeId, code), mail,
                                                         LimitsIntent(r), Ip, ct);   // TNS_SP_Lists role-limits-save compares it
        if (!created.IsSuccess) return Failure(created.Code == ErrorCodes.RateLimited ? ErrorCodes.CodeLimit : created.Code);
        outbox.Wake();   // the code goes out now
        return Success(new { challengeId, minutes = created.Data?.Minutes ?? minutes, maxTries = created.Data?.MaxTries }, "We've e-mailed you a 6-digit code.");
    }

    /// <summary>[27-12-2026] Change 052, step 2: the mailed code, then TNS_SP_Lists role-limits-save checks again, uses the code up (it
    /// is for exactly these numbers) and saves them (audited). Pushed as "roles": open Settings pages and user forms load them.</summary>
    [HttpPut("settings/role-limits")]
    [PermissionAccess(Roles.Developer)]
    public async Task<IActionResult> SaveRoleLimits([FromBody] RoleLimitsSaveRequest r, CancellationToken ct)
    {
        var challengeId = r.ChallengeId!.Value;
        var check = await auth.CheckCodeAsync(DomainCodes.Education, challengeId, crypto.CodeHash(challengeId, r.Code), ct);
        if (!check.IsSuccess)
            return Failure(check.Code, check.Code == ErrorCodes.CodeWrong ? ErrorCodes.CodeWrongMessage(check.Data?.TriesLeft) : null);
        if (check.Data is not { } c || c.UserId != Me || c.Purpose != CodePurpose.Settings) return Failure(ErrorCodes.CodeInvalid);   // mine, for this
        var result = await registry.SetupListsAsync("role-limits-save", Limits(r, challengeId), ct);
        if (!result.IsSuccess) return FromSql(result);
        await realtime.ChangedAsync(DomainCodes.Education, new ChangedMessage("roles", By: Me));
        return FromSql(result, "The accounts per role are saved.");
    }

    /// <summary>[27-12-2026] Change 052: what TNS_SP_Lists role-limits(-check / -save) reads.</summary>
    private object Limits(RoleLimitsRequest r, Guid? challengeId = null) =>
        new { actorUserId = Me, superAdmins = r.SuperAdmins, admins = r.Admins, coordinators = r.Coordinators, gateOfficers = r.GateOfficers, challengeId, ipAddress = Ip };

    /// <summary>[27-12-2026] Change 052: the code is for exactly these numbers (TNS_SP_Auth checks the form, TNS_SP_Lists compares it).</summary>
    private static string LimitsIntent(RoleLimitsRequest r) =>
        string.Create(CultureInfo.InvariantCulture, $"role-limits:{r.SuperAdmins}:{r.Admins}:{r.Coordinators}:{r.GateOfficers}");

    /// <summary>[27-12-2026] Change 052: the numbers that change, in words, for the code mail ("Admins from no limit to 3").</summary>
    private static string LimitsChange(JsonElement saved, RoleLimitsRequest r)
    {
        static string N(int v) => v == 0 ? "no limit" : v.ToString(CultureInfo.InvariantCulture);
        var parts = new List<string>();
        foreach (var (label, key, to) in new[] { ("Super Admins", "superAdmins", r.SuperAdmins), ("Admins", "admins", r.Admins),
                                                 ("Coordinators per constituency", "coordinators", r.Coordinators), ("Gate Officers", "gateOfficers", r.GateOfficers) })
        {
            int? from = saved.ValueKind == JsonValueKind.Object && saved.TryGetProperty(key, out var k) && k.TryGetProperty("max", out var m) ? m.GetInt32() : null;
            if (to is { } t && from != t) parts.Add(from is { } f ? $"{label} from {N(f)} to {N(t)}" : $"{label} {N(t)}");
        }
        return string.Join("; ", parts);
    }

    /// <summary>[24-12-2026] Change 027, step 1 of a change of the ceremony's rules (owner: "when option gets changed ... we'll send
    /// the code the respective user for verification"): the change is checked first (TNS_SP_Lists event-rules-check: NOT_FOUND,
    /// nothing to change, RANKING_LOCKED), then a 6-digit code for exactly this change is mailed to the person asking.</summary>
    [HttpPost("ceremonies/{eventId:int}/rules/code")]
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin)]
    public async Task<IActionResult> CeremonyRulesCode(int eventId, [FromBody] CeremonyRulesRequest r, CancellationToken ct)
    {
        var check = await registry.SetupListsAsync("event-rules-check", new { actorUserId = Me, eventId, r.RankingOption, r.InvitationsAllowed, r.MaxFamily, r.ConfirmationsAllowed, r.MaxStaff, r.AttendanceAllowed }, ct);   // [24-12-2026] + the family limit (029); [25-12-2026] + Confirm invitations (034); + staff limit (038); [26-12-2026] + gate check-in (045)
        if (!check.IsSuccess) return FromSql(check);
        if (!await mailMonitor.CanSendAsync()) return Failure(ErrorCodes.MailUnavailable);   // no code that can't arrive
        var me = await auth.FindByIdAsync(DomainCodes.Education, Me, withHash: false, ct);
        if (me.Data is not { } a) return Failure(me.IsSuccess ? ErrorCodes.NotFound : me.Code);
        var minutes = (await auth.CodeRulesAsync(DomainCodes.Education, ct)).Data?.Minutes ?? 10;   // the mail says how long it works
        var challengeId = Guid.NewGuid();
        var code = AuthService.NewCode();
        // [27-12-2026] the ceremony whose rules change heads the mail
        var mail = outbox.Pack(EmailTemplates.CeremonyCode(Heading((await CeremonyAsync(eventId, ct)).Name), a.Name, code, minutes, Describe(r)));
        var created = await auth.CreateCeremonyCodeAsync(DomainCodes.Education, Me, challengeId, crypto.CodeHash(challengeId, code), mail,
                                                         Intent(eventId, r), Ip, ct);   // [24-12-2026] one place (029: + the family limit)
        if (!created.IsSuccess) return Failure(created.Code == ErrorCodes.RateLimited ? ErrorCodes.CodeLimit : created.Code);
        outbox.Wake();   // the code goes out now
        return Success(new { challengeId, minutes = created.Data?.Minutes ?? minutes, maxTries = created.Data?.MaxTries }, "We've e-mailed you a 6-digit code.");
    }

    /// <summary>[24-12-2026] Change 027, step 2: the mailed code (wrong tries count, like a sign-in code), then TNS_SP_Lists event-rules
    /// checks everything again, uses the code up and saves. Every other Developer / Super Admin gets a notice mail; every open
    /// page of every person refreshes ("ceremony"), so ranks, Selected and the area follow the new rules at once.</summary>
    [HttpPut("ceremonies/{eventId:int}/rules")]
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin)]
    public async Task<IActionResult> SaveCeremonyRules(int eventId, [FromBody] CeremonyRulesSaveRequest r, CancellationToken ct)
    {
        var challengeId = r.ChallengeId!.Value;
        var check = await auth.CheckCodeAsync(DomainCodes.Education, challengeId, crypto.CodeHash(challengeId, r.Code), ct);
        if (!check.IsSuccess)
            return Failure(check.Code, check.Code == ErrorCodes.CodeWrong ? ErrorCodes.CodeWrongMessage(check.Data?.TriesLeft) : null);
        if (check.Data is not { } c || c.UserId != Me || c.Purpose != CodePurpose.Ceremony) return Failure(ErrorCodes.CodeInvalid);   // mine, for this
        var me = await auth.FindByIdAsync(DomainCodes.Education, Me, withHash: false, ct);
        var ceremony = me.Data is null ? null : (await CeremonyAsync(eventId, ct)).Name;   // [27-12-2026] named once: the heading and the row
        var notice = me.Data is { } a
            ? outbox.Pack(EmailTemplates.CeremonyChanged(Heading(ceremony!), a.Name, a.Role, ceremony!, Describe(r), DateTime.UtcNow))   // [26-12-2026] one helper (046)
            : null;
        var result = await registry.SetupListsAsync("event-rules", new
        {
            actorUserId = Me, eventId, r.RankingOption, r.InvitationsAllowed, r.MaxFamily, r.ConfirmationsAllowed, r.MaxStaff, r.AttendanceAllowed, challengeId, notice, ipAddress = Ip   // [24-12-2026] + MaxFamily (029); [25-12-2026] + (034); + MaxStaff (038); [26-12-2026] + (045)
        }, ct);
        if (!result.IsSuccess) return FromSql(result);
        if (notice is not null) outbox.Wake();
        await realtime.ChangedAsync(DomainCodes.Education, new ChangedMessage("ceremony", By: Me));
        return FromSql(result, "The ceremony rules are saved.");
    }

    /// <summary>[26-12-2026] Change 046, step 1 of starting, closing or reopening a ceremony (owner: "The start and closed status will
    /// be updated or changed through developer and SA role only"): TNS_SP_Lists event-status-check first (nothing to change,
    /// ANOTHER_CEREMONY_LIVE, CEREMONY_NOT_LATEST, EVENT_YEAR_PAST), then a 6-digit code for exactly this change, as the rules.</summary>
    [HttpPost("ceremonies/{eventId:int}/status/code")]
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin)]
    public async Task<IActionResult> CeremonyStatusCode(int eventId, [FromBody] CeremonyStatusRequest r, CancellationToken ct)
    {
        var check = await registry.SetupListsAsync("event-status-check", new { actorUserId = Me, eventId, r.Status }, ct);
        if (!check.IsSuccess) return FromSql(check);
        if (!await mailMonitor.CanSendAsync()) return Failure(ErrorCodes.MailUnavailable);   // no code that can't arrive
        var me = await auth.FindByIdAsync(DomainCodes.Education, Me, withHash: false, ct);
        if (me.Data is not { } a) return Failure(me.IsSuccess ? ErrorCodes.NotFound : me.Code);
        var (name, old) = await CeremonyAsync(eventId, ct);
        var minutes = (await auth.CodeRulesAsync(DomainCodes.Education, ct)).Data?.Minutes ?? 10;
        var challengeId = Guid.NewGuid();
        var code = AuthService.NewCode();
        var mail = outbox.Pack(EmailTemplates.CeremonyStatusCode(Heading(name), a.Name, code, minutes, $"{StatusVerb(r.Status, old)} {name}"));   // [27-12-2026] + heading
        var created = await auth.CreateCeremonyCodeAsync(DomainCodes.Education, Me, challengeId, crypto.CodeHash(challengeId, code), mail,
                                                         string.Create(CultureInfo.InvariantCulture, $"S:{eventId}:{r.Status}"), Ip, ct);   // TNS_SP_Lists compares it
        if (!created.IsSuccess) return Failure(created.Code == ErrorCodes.RateLimited ? ErrorCodes.CodeLimit : created.Code);
        outbox.Wake();   // the code goes out now
        return Success(new { challengeId, minutes = created.Data?.Minutes ?? minutes, maxTries = created.Data?.MaxTries }, "We've e-mailed you a 6-digit code.");
    }

    /// <summary>[26-12-2026] Change 046, step 2: the mailed code, then TNS_SP_Lists event-status checks everything again (the row locked to
    /// the end: a save in progress finishes first, every later one sees the new status), uses the code up and saves. Every other
    /// Developer / Super Admin gets a notice mail; every open page of every person refreshes ("ceremony").</summary>
    [HttpPut("ceremonies/{eventId:int}/status")]
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin)]
    public async Task<IActionResult> SaveCeremonyStatus(int eventId, [FromBody] CeremonyStatusSaveRequest r, CancellationToken ct)
    {
        var challengeId = r.ChallengeId!.Value;
        var check = await auth.CheckCodeAsync(DomainCodes.Education, challengeId, crypto.CodeHash(challengeId, r.Code), ct);
        if (!check.IsSuccess)
            return Failure(check.Code, check.Code == ErrorCodes.CodeWrong ? ErrorCodes.CodeWrongMessage(check.Data?.TriesLeft) : null);
        if (check.Data is not { } c || c.UserId != Me || c.Purpose != CodePurpose.Ceremony) return Failure(ErrorCodes.CodeInvalid);   // mine, for this
        var me = await auth.FindByIdAsync(DomainCodes.Education, Me, withHash: false, ct);
        var (name, old) = await CeremonyAsync(eventId, ct);
        var verb = StatusVerb(r.Status, old);
        var notice = me.Data is { } a ? outbox.Pack(EmailTemplates.CeremonyStatusChanged(Heading(name), a.Name, a.Role, name, verb, DateTime.UtcNow)) : null;   // [27-12-2026] + heading
        var result = await registry.SetupListsAsync("event-status", new { actorUserId = Me, eventId, r.Status, challengeId, notice, ipAddress = Ip }, ct);
        if (!result.IsSuccess) return FromSql(result);
        if (notice is not null) outbox.Wake();
        await realtime.ChangedAsync(DomainCodes.Education, new ChangedMessage("ceremony", By: Me));
        return FromSql(result, verb switch
        {
            "close" => "The ceremony is closed. Every page now only looks.",
            "reopen" => "The ceremony is live again.",
            _ => "The ceremony is live. Registration and everything else work now.",
        });
    }

    // ── [02-01-2027] Change 059 (owner point 5): a closed ceremony's personal data is deleted once the higher authority has
    //    approved it (5a Developer and Super Admin; 5b the signed approval letter as a PDF; 5c kept: name, school, constituency,
    //    standard, total, rank) ──

    private const string LettersFolder = "education/ceremonies/approvals/";   // encrypted, as the Aadhaar proofs
    private const int LettersPerDay = 5;

    /// <summary>Step 0: what goes and what is kept (TNS_SP_CeremonyData purge-check: FORBIDDEN, NOT_FOUND, CEREMONY_NOT_CLOSED, CEREMONY_PURGED).</summary>
    [HttpGet("ceremonies/{eventId:int}/personal-data")]
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin)]
    public async Task<IActionResult> CeremonyData(int eventId, CancellationToken ct) =>
        FromSql(await registry.CeremonyDataAsync("purge-check", new { actorUserId = Me, eventId }, ct));

    /// <summary>Step 1: the checks again, then a 6-digit code for exactly this (intent "P:eventId"; TNS_SP_CeremonyData compares it).</summary>
    [HttpPost("ceremonies/{eventId:int}/personal-data/code")]
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin)]
    public async Task<IActionResult> CeremonyDataCode(int eventId, CancellationToken ct)
    {
        var check = await registry.CeremonyDataAsync("purge-check", new { actorUserId = Me, eventId }, ct);
        if (!check.IsSuccess) return FromSql(check);
        if (!await mailMonitor.CanSendAsync()) return Failure(ErrorCodes.MailUnavailable);   // no code that can't arrive
        var me = await auth.FindByIdAsync(DomainCodes.Education, Me, withHash: false, ct);
        if (me.Data is not { } a) return Failure(me.IsSuccess ? ErrorCodes.NotFound : me.Code);
        var name = CeremonyName(check.Data);
        var minutes = (await auth.CodeRulesAsync(DomainCodes.Education, ct)).Data?.Minutes ?? 10;
        var challengeId = Guid.NewGuid();
        var code = AuthService.NewCode();
        var mail = outbox.Pack(EmailTemplates.CeremonyDataCode(Heading(name), a.Name, code, minutes, name, check.Data.GetProperty("students").GetInt32()));
        var created = await auth.CreateCeremonyCodeAsync(DomainCodes.Education, Me, challengeId, crypto.CodeHash(challengeId, code), mail,
                                                         string.Create(CultureInfo.InvariantCulture, $"P:{eventId}"), Ip, ct);
        if (!created.IsSuccess) return Failure(created.Code == ErrorCodes.RateLimited ? ErrorCodes.CodeLimit : created.Code);
        outbox.Wake();
        return Success(new { challengeId, minutes = created.Data?.Minutes ?? minutes, maxTries = created.Data?.MaxTries }, "We've e-mailed you a 6-digit code.");
    }

    /// <summary>Step 2: the letter (a plain PDF, scanned, stored encrypted), the mailed code, then TNS_SP_CeremonyData purge-start checks
    /// everything again with the ceremony locked, uses the code up and records the letter; a refusal removes the stored letter
    /// again. Every other Developer / Super Admin gets a notice mail; the deletion itself runs in the background.</summary>
    [HttpPost("ceremonies/{eventId:int}/personal-data")]
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin)]
    [EnableRateLimiting(RateLimitPolicies.Upload)]
    [RequestSizeLimit(PdfRules.MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = PdfRules.MaxRequestBytes)]
    public async Task<IActionResult> DeleteCeremonyData(int eventId, [FromForm] CeremonyDataDeleteRequest r, CancellationToken ct)
    {
        if (r.Letter is null) return Failure(ErrorCodes.ApprovalLetterRequired);
        var letter = PdfRules.Check(r.Letter, ErrorCodes.ApprovalLetterInvalid, ErrorCodes.ApprovalLetterLocked);   // refused before the code is checked
        var challengeId = r.ChallengeId!.Value;
        var check = await auth.CheckCodeAsync(DomainCodes.Education, challengeId, crypto.CodeHash(challengeId, r.Code), ct);
        if (!check.IsSuccess)
            return Failure(check.Code, check.Code == ErrorCodes.CodeWrong ? ErrorCodes.CodeWrongMessage(check.Data?.TriesLeft) : null);
        if (check.Data is not { } c || c.UserId != Me || c.Purpose != CodePurpose.Ceremony) return Failure(ErrorCodes.CodeInvalid);   // mine, for this
        var facts = await registry.CeremonyDataAsync("purge-check", new { actorUserId = Me, eventId }, ct);   // nothing stored for a refusal
        if (!facts.IsSuccess) return FromSql(facts);
        var name = CeremonyName(facts.Data);
        var saved = await photos.SaveSecretAsync(LettersFolder, LettersPerDay, Me, "approval-letter.pdf", PdfRules.ContentType, letter, ct);
        var me = await auth.FindByIdAsync(DomainCodes.Education, Me, withHash: false, ct);
        var notice = me.Data is { } a
            ? outbox.Pack(EmailTemplates.CeremonyDataDeleted(Heading(name), a.Name, a.Role, name, facts.Data.GetProperty("students").GetInt32(), DateTime.UtcNow))
            : null;
        var result = await photos.RecordAsync([saved.StorageKey], () => registry.CeremonyDataAsync("purge-start", new
        {
            actorUserId = Me, eventId, challengeId, notice, ipAddress = Ip,
            letter = new { saved.StorageKey, saved.FileName, saved.ContentType, sizeBytes = letter.Length },   // the PDF's own size (at most 2 MB)
        }, ct));
        if (!result.IsSuccess) return FromSql(result);
        if (notice is not null) outbox.Wake();
        purger.Wake();
        await realtime.ChangedAsync(DomainCodes.Education, new ChangedMessage("ceremony", By: Me));
        return FromSql(result, "Deleting the personal data has started. It carries on by itself; this page shows when it is done.");
    }

    /// <summary>[02-01-2027] Change 059: "Ceremony 2026", as the other ceremony mails name it (TNS_SP_CeremonyData purge-check: title, year).</summary>
    private static string CeremonyName(JsonElement data) =>
        InvitationPdf.Ceremony(new InvitationEvent(data.GetProperty("title").GetString() ?? "", data.GetProperty("year").GetInt32()));

    /// <summary>[27-12-2026] The heading of a ceremony's mails: Government of Tamil Nadu / Education Services / that ceremony.</summary>
    private MailHeading Heading(string ceremony) => headings.For(DomainCodes.Education, ceremony);

    /// <summary>[26-12-2026] Change 046: the move in one word, for the two mails: 3 = close; 2 = reopen a closed one, else start.</summary>
    private static string StatusVerb(byte status, int old) => status == 3 ? "close" : old == 3 ? "reopen" : "start";

    /// <summary>[24-12-2026] The rules in words, for the two mails (the app shows the same two names).</summary>
    private static string Describe(CeremonyRulesRequest r) =>
        (r.RankingOption == 2 ? "results by students' home constituency" : "results by the schools' constituency") +
        (r.InvitationsAllowed ? ", ceremony invitations allowed" : ", ceremony invitations not allowed yet") +
        // [24-12-2026] change 029: the family limit, when it is part of the change
        (r.MaxFamily is byte n ? $", up to {n} family member{(n == 1 ? "" : "s")} per selected student" : "") +
        // [25-12-2026] change 034: the Confirm invitations rule, when it is part of the change
        (r.ConfirmationsAllowed switch { true => ", invitations being confirmed (registration closed)", false => ", invitations not confirmed yet", _ => "" }) +
        // [25-12-2026] change 038: the staff limit of a Selected school, when it is part of the change
        (r.MaxStaff is byte s ? $", up to {s} staff member{(s == 1 ? "" : "s")} per selected school" : "") +
        // [26-12-2026] change 045: the gate check-in rule, when it is part of the change
        (r.AttendanceAllowed switch { true => ", check-in at the ceremony gate on", false => ", check-in at the ceremony gate off", _ => "" });

    /// <summary>[24-12-2026] The ONE change a ceremony code is for (TNS_SP_Lists event-rules compares it): "eventId:option:invitations",
    /// + ":familyLimit" when it is sent (change 029).</summary>
    /// [25-12-2026] + ":0|1" (Confirm invitations, change 034) when it is sent; TNS_SP_Lists refuses it without the limit.
    /// [25-12-2026] + ":staffLimit" (change 038) when it is sent; TNS_SP_Lists refuses it without Confirm invitations.
    /// [26-12-2026] + ":0|1" (the gate check-in rule, change 045) when it is sent; TNS_SP_Lists refuses it without the staff limit.
    private static string Intent(int eventId, CeremonyRulesRequest r) =>
        string.Create(CultureInfo.InvariantCulture, $"{eventId}:{r.RankingOption}:{(r.InvitationsAllowed ? 1 : 0)}{(r.MaxFamily is byte n ? $":{n}" : "")}{(r.ConfirmationsAllowed is bool c ? (c ? ":1" : ":0") : "")}{(r.MaxStaff is byte s ? $":{s}" : "")}{(r.AttendanceAllowed is bool g ? (g ? ":1" : ":0") : "")}");

    /// <summary>[24-12-2026] "Ceremony 2026 (2026)" for the notice mail (TNS_SP_Lists event-list: a few rows).
    /// [26-12-2026] Change 046: + its status now (1 Not started, 2 Live, 3 Closed; 0 not found), so the mails can say start or reopen.
    /// [27-12-2026] "Ceremony 2026" (was "Ceremony 2026 (2026)"): named as the invitations and the mails' heading name it.</summary>
    private async Task<(string Name, int Status)> CeremonyAsync(int eventId, CancellationToken ct)
    {
        var list = await registry.SetupListsAsync("event-list", new { actorUserId = Me }, ct);
        if (list.IsSuccess && list.Data.ValueKind == JsonValueKind.Array)
            foreach (var e in list.Data.EnumerateArray())
                if (e.TryGetProperty("id", out var id) && id.GetInt32() == eventId)
                    return (InvitationPdf.Ceremony(new InvitationEvent(e.GetProperty("title").GetString() ?? "", e.GetProperty("year").GetInt32())),
                            e.TryGetProperty("status", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetInt32() : 0);
        return ("The ceremony", 0);
    }

    /// <summary>A saved change: open pages of every signed-in person load the new lists (quiet push, numbers only).</summary>
    private async Task<IActionResult> Changed(SqlResult<JsonElement> result, string message)
    {
        if (result.IsSuccess) await realtime.ChangedAsync(DomainCodes.Education, new ChangedMessage("lists", By: Me)); // [21-12-2026] + By
        return FromSql(result, message);
    }
}
