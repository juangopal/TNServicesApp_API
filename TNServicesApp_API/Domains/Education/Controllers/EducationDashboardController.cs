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
[PermissionAccess(Roles.SuperAdmin, Roles.Admin, Roles.Staff, Roles.EduStaff, Roles.Validator)]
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
    [PermissionAccess(Roles.SuperAdmin, Roles.Admin)]
    public async Task<IActionResult> InsertSslc([FromBody] StudentsInsertRequest request, CancellationToken ct) =>
        FromSql(await repository.InsertSslcAsync(request, ct), "Student record saved.");

    [HttpPost("hsc")]
    [PermissionAccess(Roles.SuperAdmin, Roles.Admin)]
    public async Task<IActionResult> InsertHsc([FromBody] HscInsertRequest request, CancellationToken ct) =>
        FromSql(await repository.InsertHscAsync(request, ct), "Student record saved.");
}
