using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TNServicesApp_API.Common.Http;
using TNServicesApp_API.Common.Security;
using TNServicesApp_API.Domains.Education.Models;
using TNServicesApp_API.Domains.Education.Repositories;

namespace TNServicesApp_API.Domains.Education.Controllers;

/// <summary>
/// [20-12-2026] New (change 021). The lists every form needs (every role) and the constituencies (Developer and Super
/// Admin add or change them; TNS_SP_Lists checks the role again).
///   GET  /api/education/lists                 genders, mediums, subjects, groups, constituencies, school types... (kept 10 min)
///   GET  /api/education/constituencies        every constituency with its schools and students (this ceremony)
///   POST /api/education/constituencies        add;  PUT /api/education/constituencies/{id}  change
/// </summary>
[Route("api/education")]
[Authorize]
[DomainAccess(DomainCodes.Education)]
public sealed class EducationPlacesController(IEducationRegistryRepository registry) : ApiControllerBase
{
    private int Me => User.GetAccountId() ?? 0;
    private string? Ip => ClientInfo.GetIp(HttpContext);

    [HttpGet("lists")]
    public async Task<IActionResult> Lists(CancellationToken ct) => FromSql(await registry.ListsAsync(ct));

    [HttpGet("constituencies")]
    [NavPage("constituencies")]   // [01-01-2027] change 054: refused when the Developer switched this page off for the role
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin)]
    public async Task<IActionResult> Constituencies(CancellationToken ct) => FromSql(await registry.ConstituenciesAsync(Me, ct));

    [HttpPost("constituencies")]
    [NavPage("constituencies")]   // [01-01-2027] change 054: refused when the Developer switched this page off for the role
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin)]
    public async Task<IActionResult> Add([FromBody] ConstituencySaveRequest request, CancellationToken ct) =>
        FromSql(await registry.SaveConstituencyAsync(Me, null, request, Ip, ct), "Constituency added.");

    [HttpPut("constituencies/{constituencyId:int}")]
    [NavPage("constituencies")]   // [01-01-2027] change 054: refused when the Developer switched this page off for the role
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin)]
    public async Task<IActionResult> Change(short constituencyId, [FromBody] ConstituencySaveRequest request, CancellationToken ct) =>
        FromSql(await registry.SaveConstituencyAsync(Me, constituencyId, request, Ip, ct), "Saved.");
}
