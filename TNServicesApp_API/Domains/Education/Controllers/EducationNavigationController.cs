using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using TNServicesApp_API.Common.Auth;
using TNServicesApp_API.Common.Data;
using TNServicesApp_API.Common.Http;
using TNServicesApp_API.Common.Mail;
using TNServicesApp_API.Common.Realtime;
using TNServicesApp_API.Common.Security;
using TNServicesApp_API.Domains.Education.Models;
using TNServicesApp_API.Domains.Education.Repositories;

namespace TNServicesApp_API.Domains.Education.Controllers;

/// <summary>
/// [01-01-2027] New (change 054; owner: "need to store the navlinks based on the roles and roleid. so FE just fetching the api once
/// ... configure this functionality in the FE of settings page ... by developer only"). TNS_SP_Navigation decides everything:
///   GET  /api/education/navigation                  the signed-in person's menu (their role's pages that are on, in order)
///   GET  /api/education/settings/navigation         Developer: every page x role (on / off / locked / not made for the role)
///   POST /api/education/settings/navigation/code    Developer: TNS_SP_Navigation checks the change, then a 6-digit code for exactly it
///   PUT  /api/education/settings/navigation         Developer + the code: saved (audited), pushed as "navigation"
/// [02-01-2027] Change 063 (owner: "control the download option through settings page of developer account. like navlink doing
/// through setting page"): the same two steps for the Download buttons (dbo.RoleDownloadPages), its own code (a menus code can't
/// save downloads, nor the other way round), nobody signed out (the button appears or goes at once; the server refuses too):
///   POST /api/education/settings/navigation/downloads/code    Developer: TNS_SP_Navigation download-check, then the code
///   PUT  /api/education/settings/navigation/downloads         Developer + the code: download-save (audited), pushed as "navigation"
/// </summary>
[Route("api/education")]
[DomainAccess(DomainCodes.Education)]
public sealed class EducationNavigationController(IEducationRegistryRepository registry, NavigationAccess access, IRealtimeNotifier realtime,
                                                  AuthStore auth, MailOutbox outbox, MailHeadings headings, MailMonitor mailMonitor, DataCrypto crypto)
    : ApiControllerBase
{
    private int Me => User.GetAccountId() ?? 0;
    private string? Ip => ClientInfo.GetIp(HttpContext);

    [HttpGet("navigation")]
    public async Task<IActionResult> Menu(CancellationToken ct) =>
        FromSql(await registry.NavigationAsync("menu", new { actorUserId = Me }, ct));

    [HttpGet("settings/navigation")]
    [PermissionAccess(Roles.Developer)]
    public async Task<IActionResult> Matrix(CancellationToken ct) =>
        FromSql(await registry.NavigationAsync("matrix", new { actorUserId = Me }, ct));

    /// <summary>Step 1: TNS_SP_Navigation checks the switches (each a page made for that role and not locked; something must change) and
    /// answers the change's fingerprint, which the code is bound to; then the code goes to the Developer.</summary>
    [HttpPost("settings/navigation/code")]
    [PermissionAccess(Roles.Developer)]
    public Task<IActionResult> Code([FromBody] NavigationRequest r, CancellationToken ct) =>
        SendCodeAsync("check", r, EmailTemplates.NavigationCode, ct);   // [02-01-2027] change 063: the steps shared with the downloads

    /// <summary>[02-01-2027] Change 063: step 1 for the Download buttons: each switch a page with a Download that is made for the role,
    /// something must change; the code is bound to exactly this change.</summary>
    [HttpPost("settings/navigation/downloads/code")]
    [PermissionAccess(Roles.Developer)]
    public Task<IActionResult> DownloadsCode([FromBody] NavigationRequest r, CancellationToken ct) =>
        SendCodeAsync("download-check", r, EmailTemplates.DownloadsCode, ct);

    /// <summary>[02-01-2027] Change 063: step 1 of the menus (unchanged) and of the downloads: the check, then the code by mail.</summary>
    private async Task<IActionResult> SendCodeAsync(string queryType, NavigationRequest r,
                                                    Func<MailHeading, string, string, int, string, MailContent> template, CancellationToken ct)
    {
        var check = await registry.NavigationAsync(queryType, Input(r), ct);
        if (!check.IsSuccess) return FromSql(check);
        if (!await mailMonitor.CanSendAsync()) return Failure(ErrorCodes.MailUnavailable);   // no code that can't arrive
        var me = await auth.FindByIdAsync(DomainCodes.Education, Me, withHash: false, ct);
        if (me.Data is not { } a) return Failure(me.IsSuccess ? ErrorCodes.NotFound : me.Code);
        var minutes = (await auth.CodeRulesAsync(DomainCodes.Education, ct)).Data?.Minutes ?? 10;
        var challengeId = Guid.NewGuid();
        var code = AuthService.NewCode();
        var mail = outbox.Pack(template(await headings.ForAsync(DomainCodes.Education, ct), a.Name, code, minutes, Change(check.Data)));
        var created = await auth.CreateSettingsCodeAsync(DomainCodes.Education, Me, challengeId, crypto.CodeHash(challengeId, code), mail,
                                                         check.Data.GetProperty("intent").GetString()!, Ip, ct);
        if (!created.IsSuccess) return Failure(created.Code == ErrorCodes.RateLimited ? ErrorCodes.CodeLimit : created.Code);
        outbox.Wake();
        return Success(new { challengeId, minutes = created.Data?.Minutes ?? minutes, maxTries = created.Data?.MaxTries }, "We've e-mailed you a 6-digit code.");
    }

    /// <summary>Step 2: the code, then TNS_SP_Navigation saves exactly the change it was mailed for and ends every session of the changed roles
    /// (owner: "the user must be logged [out] from everywhere ... through socket"): their tabs are closed live with the reason, at once.
    /// Every other open app reloads its menu (push).</summary>
    [HttpPut("settings/navigation")]
    [PermissionAccess(Roles.Developer)]
    public async Task<IActionResult> Save([FromBody] NavigationSaveRequest r, CancellationToken ct)
    {
        if (await RefuseCodeAsync(r, ct) is { } refused) return refused;   // [02-01-2027] change 063: the code check shared with the downloads
        var result = await registry.NavigationAsync("save", Input(r, r.ChallengeId), ct);
        if (!result.IsSuccess) return FromSql(result);
        access.Forget();   // the server's own page checks read the new switches at once
        if (result.Data.TryGetProperty("endedSessionIds", out var ids))   // refused at once over HTTP too (MarkEnded), sockets closed
            await realtime.SessionsEndedAsync(ids.EnumerateArray().Select(x => x.GetGuid()).ToArray(), ErrorCodes.SessionAccessChanged);
        await realtime.ChangedAsync(DomainCodes.Education, new ChangedMessage("navigation", By: Me));
        var signedOut = result.Data.GetProperty("signedOut").GetInt32();   // only counts go back: never other people's session ids
        return Success(new { changed = result.Data.GetProperty("changed").GetInt32(), signedOut }, signedOut > 0 ? $"The menus are saved. {signedOut} signed-in {(signedOut == 1 ? "person was" : "people were")} signed out to get their new permissions." : "The menus are saved.");   // [01-01-2027] "permissions" (owner)
    }

    /// <summary>[02-01-2027] Change 063: step 2 for the Download buttons: the code, then TNS_SP_Navigation download-save saves exactly the
    /// change it was mailed for (audited downloads.changed). Nobody is signed out: every open app reloads its menu (push), so a Download
    /// button appears or goes at once, and the Download route refuses a switched-off page anyway (DOWNLOAD_OFF).</summary>
    [HttpPut("settings/navigation/downloads")]
    [PermissionAccess(Roles.Developer)]
    public async Task<IActionResult> SaveDownloads([FromBody] NavigationSaveRequest r, CancellationToken ct)
    {
        if (await RefuseCodeAsync(r, ct) is { } refused) return refused;
        var result = await registry.NavigationAsync("download-save", Input(r, r.ChallengeId), ct);
        if (!result.IsSuccess) return FromSql(result);
        access.Forget();   // the Download route reads the new switches at once
        await realtime.ChangedAsync(DomainCodes.Education, new ChangedMessage("navigation", By: Me));
        return Success(new { changed = result.Data.GetProperty("changed").GetInt32() }, "The downloads are saved.");
    }

    /// <summary>[02-01-2027] Change 063: the mailed code of step 2 (moved here unchanged from Save): wrong, used up or not this
    /// Developer's settings code = refused.</summary>
    private async Task<IActionResult?> RefuseCodeAsync(NavigationSaveRequest r, CancellationToken ct)
    {
        var challengeId = r.ChallengeId!.Value;
        var check = await auth.CheckCodeAsync(DomainCodes.Education, challengeId, crypto.CodeHash(challengeId, r.Code), ct);
        if (!check.IsSuccess)
            return Failure(check.Code, check.Code == ErrorCodes.CodeWrong ? ErrorCodes.CodeWrongMessage(check.Data?.TriesLeft) : null);
        if (check.Data is not { } c || c.UserId != Me || c.Purpose != CodePurpose.Settings) return Failure(ErrorCodes.CodeInvalid);
        return null;
    }

    private object Input(NavigationRequest r, Guid? challengeId = null) =>
        new { actorUserId = Me, challengeId, ipAddress = Ip, items = r.Items.Select(i => new { roleId = i.RoleId, pageKey = i.PageKey, isOn = i.IsOn }) };

    /// <summary>The change in words for the mail: "Results for Admin: off; Subjects for Coordinator: on".</summary>
    private static string Change(JsonElement check) =>
        string.Join("; ", check.GetProperty("changes").EnumerateArray().Select(x =>
            $"{x.GetProperty("title").GetString()} for {x.GetProperty("roleName").GetString()}: {(x.GetProperty("isOn").GetBoolean() ? "on" : "off")}"));
}
