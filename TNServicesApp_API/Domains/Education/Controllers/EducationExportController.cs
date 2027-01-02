using System.Collections.Frozen;
using System.ComponentModel.DataAnnotations;   // [02-01-2027] change 062: the history's query checks
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TNServicesApp_API.Common.Http;
using TNServicesApp_API.Common.Realtime;   // [02-01-2027] change 062: "downloads" pushed
using TNServicesApp_API.Common.Security;
using TNServicesApp_API.Domains.Education.Documents;
using TNServicesApp_API.Domains.Education.Models;
using TNServicesApp_API.Domains.Education.Repositories;   // [02-01-2027] change 061

namespace TNServicesApp_API.Domains.Education.Controllers;

/// <summary>
/// [02-01-2027] New (the Download feature). POST api/education/export/pdf: a page's rows as a PDF (ExportPdf). Who may:
///   - the page the rows come from must be switched on for the person's role (Settings > Menus per role; NavigationAccess, fail
///     closed: database unreadable = 503);
///   - the Students list only for the Developer, Super Admin, Admin and Coordinator (owner), never a Staff login.
///     [02-01-2027] Change 065 (owner: "Let staff role has download option in the students page"): that fixed rule is gone; the
///     switches decide for every page (the page on for the role, its Download on). A Staff login's list is its own school's.
/// The rows are the ones the page already showed this person (their own area, as every list answers); the file is stamped with
/// who downloaded it and when, from the sign-in. Refused in plain words beyond one file's size (EXPORT_TOO_LARGE); the file itself is
/// never saved. The upload limit (20 a minute per person, appsettings RateLimit) keeps a heavy file from being asked for again and again.
/// [02-01-2027] Change 061 (owner: "Keeping a record of who downloaded what ... you can implement"): once the file is drawn,
/// TNS_SP_Exports checks the person and the page again (active, the page on for their role, students not for Staff) and writes one
/// audit row export.downloaded (who, the page, the title, the rows, what was chosen, the address). No row = no file (fail closed).
/// [02-01-2027] Change 062 (owner: "let developer and SA able to see the downloaded history in their settings page"): GET
/// api/education/export/history (Developer, Super Admin; TNS_SP_Exports list checks again), and every recorded download is pushed
/// quietly as "downloads" (no details): an open history reloads, nobody asks again and again.
/// [02-01-2027] Change 063 (owner: "control the download option through settings page of developer account. like navlink"): the
/// page's Download must also be on for the person's role (Settings > Downloads per role; NavigationAccess, fail closed), else
/// DOWNLOAD_OFF in plain words. TNS_SP_Exports log checks the same switch again.
/// </summary>
[Route("api/education/export")]
[Authorize]
[DomainAccess(DomainCodes.Education)]
public sealed class EducationExportController(NavigationAccess access, IEducationRegistryRepository registry, IRealtimeNotifier realtime)   // [02-01-2027] change 061: + registry; 062: + realtime
    : ApiControllerBase
{
    // the kind -> its menu page (dbo.NavPages.PageKey)
    private static readonly FrozenDictionary<string, string> Pages = new Dictionary<string, string>
    {
        ["students"] = "students", ["results"] = "results", ["attendance"] = "attendance", ["previous"] = "previous-ceremonies",
        ["users"] = "users", ["constituencies"] = "constituencies", ["subjects"] = "subjects", ["schools"] = "schools", ["profile"] = "profile",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    [HttpPost("pdf")]
    [EnableRateLimiting(RateLimitPolicies.Upload)]
    [RequestSizeLimit(ExportLimits.MaxRequestBytes)]
    public async Task<IActionResult> Pdf([FromBody] ExportRequest request, CancellationToken ct)
    {
        var role = User.GetRole() ?? string.Empty;
        // [02-01-2027] change 065: the students-only-for-roles-1-4 check removed (was: request.Kind == "students" && role is not
        // (Developer or SuperAdmin or Admin or Coordinator) -> FORBIDDEN); the page and Download switches below decide
        var allowed = await access.AllowsAsync(role, Pages[request.Kind], ct);
        if (allowed != true) return Failure(allowed is null ? ErrorCodes.ServiceUnavailable : ErrorCodes.Forbidden);
        var download = await access.CanDownloadAsync(role, Pages[request.Kind], ct);   // [02-01-2027] change 063
        if (download != true) return Failure(download is null ? ErrorCodes.ServiceUnavailable : ErrorCodes.DownloadOff);
        if (ExportPdf.Check(request) is { } problem) return Failure(problem);

        var at = DateTime.UtcNow;
        var name = User.FindFirstValue(AppClaims.Name) ?? "-";
        var pdf = ExportPdf.Build(request, name, ExportPdf.RoleName(role), at);
        // [02-01-2027] change 061: the record first; refused or the database unreachable -> no file
        var record = await registry.ExportsAsync("log", new
        {
            actorUserId = User.GetAccountId() ?? 0, kind = request.Kind, title = request.Title, rows = ExportPdf.RowCount(request),
            chosen = Chosen(request), ipAddress = ClientInfo.GetIp(HttpContext),
        }, ct);
        if (!record.IsSuccess) return Failure(record.Code);
        _ = realtime.ChangedAsync(DomainCodes.Education, new ChangedMessage("downloads"));   // [02-01-2027] change 062: the open histories reload
        Response.Headers.CacheControl = "no-store";
        return File(pdf, "application/pdf", ExportPdf.FileName(request, at));
    }

    /// <summary>[02-01-2027] Change 062: the download history, newest first, a page at a time; search and one page's files only
    /// (pageKey = a menu page, as Pages).</summary>
    [HttpGet("history")]
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin)]
    public async Task<IActionResult> History([FromQuery, Range(1, 10_000)] int page = 1, [FromQuery, Range(1, 50)] int pageSize = 10,
                                             [FromQuery, StringLength(60)] string? search = null, [FromQuery] string? pageKey = null,
                                             CancellationToken ct = default)
    {
        if (pageKey is not null && !Pages.Values.Contains(pageKey)) return Failure(ErrorCodes.InvalidInput);
        return FromSql(await registry.ExportsAsync("list", new { actorUserId = User.GetAccountId() ?? 0, page, pageSize, search, pageKey }, ct));
    }

    // [02-01-2027] change 061: what the person chose on the page, for the record ("Who: Students; List: Checked in"); the database
    // keeps the first 400 letters
    private static string Chosen(ExportRequest r)
    {
        var text = string.Join("; ", (r.Subtitle is { Length: > 0 } s ? [s] : Enumerable.Empty<string>())
                                     .Concat(r.Filters.Select(f => $"{f.Label}: {f.Value}")));
        return text.Length > 400 ? text[..400] : text;
    }
}
