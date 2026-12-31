using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TNServicesApp_API.Common.Http;
using TNServicesApp_API.Common.Security;
using TNServicesApp_API.Domains.Education.Models;
using TNServicesApp_API.Domains.Education.Repositories;

namespace TNServicesApp_API.Domains.Education.Controllers;

/// <summary>
/// Education dashboard. Locked to the "education" domain: a token issued for
/// another service is rejected even if the role would match.
/// </summary>
[Route("api/education/dashboard")]
[Authorize]
[DomainAccess(DomainCodes.Education)]
// [17-12-2026] the five roles of dbo.Roles (Edu-Staff and Validator no longer exist)
// [21-12-2026] Coordinator + Staff removed: these old summaries are whole-state figures from the old tables (no area rule),
// so only the whole-state roles may read them (owner: "coordinator's dashboard must be with its constituency data ...
// only"). The app's dashboard uses api/education/students/dashboard (TNS_016, area-checked); this old API is removed later.
[PermissionAccess(Roles.Developer, Roles.SuperAdmin, Roles.Admin)]
public sealed class EducationDashboardController(IEducationDashboardRepository repository) : ApiControllerBase
{
    [HttpGet("sslc-summary")]
    public async Task<IActionResult> SslcSummary(CancellationToken ct)
    {
        var raw = await repository.GetSslcSummaryAsync(ct);
        return raw.IsPass ? RawJsonSuccess(raw.Json ?? "[]") : Failure(ErrorCodes.DbError);
    }

    [HttpGet("hsc-summary")]
    public async Task<IActionResult> HscSummary(CancellationToken ct)
    {
        var raw = await repository.GetHscSummaryAsync(ct);
        return raw.IsPass ? RawJsonSuccess(raw.Json ?? "[]") : Failure(ErrorCodes.DbError);
    }

    [HttpPost("sslc")]
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin, Roles.Admin)]   // [17-12-2026] + Developer
    public async Task<IActionResult> InsertSslc([FromBody] StudentsInsertRequest request, CancellationToken ct) =>
        FromSql(await repository.InsertSslcAsync(request, ct), "Student record saved.");

    [HttpPost("hsc")]
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin, Roles.Admin)]   // [17-12-2026] + Developer
    public async Task<IActionResult> InsertHsc([FromBody] HscInsertRequest request, CancellationToken ct) =>
        FromSql(await repository.InsertHscAsync(request, ct), "Student record saved.");
}
