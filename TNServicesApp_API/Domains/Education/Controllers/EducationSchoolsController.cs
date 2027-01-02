using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TNServicesApp_API.Common.Http;
using TNServicesApp_API.Common.Security;
using TNServicesApp_API.Domains.Education.Models;
using TNServicesApp_API.Domains.Education.Repositories;

namespace TNServicesApp_API.Domains.Education.Controllers;

/// <summary>
/// [20-12-2026] New (change 021). Schools: Developer, Super Admin and Admin add, change and switch them on or off (a new
/// school gets its School ID, e.g. SCH-000123, from the database). The picker is for every role: the switched-on schools
/// of the person's own area, for the student form. TNS_SP_Schools checks the role and the area again.
/// [25-12-2026] Change 038 (owner: "Staff login too"): a Staff login reads the list and one school, their own school only (TNS_SP_Schools
/// list / get; it gets the Schools menu for the ceremony staff of a Selected school); adding and changing schools stay as they were.
/// </summary>
[Route("api/education/schools")]
[Authorize]
[DomainAccess(DomainCodes.Education)]
[PermissionAccess(Roles.Developer, Roles.SuperAdmin, Roles.Admin, Roles.Coordinator)]   // [21-12-2026] + Coordinator: own constituency (TNS_SP_Schools)
public sealed class EducationSchoolsController(IEducationRegistryRepository registry) : ApiControllerBase
{
    private int Me => User.GetAccountId() ?? 0;
    private string? Ip => ClientInfo.GetIp(HttpContext);

    /// <summary>One page of schools with their student counts (search, filters, sort and paging in SQL).</summary>
    [HttpPost("list")]
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin, Roles.Admin, Roles.Coordinator, Roles.Staff)]   // [25-12-2026] 038: + Staff (own school)
    public async Task<IActionResult> List([FromBody] PagedRequest request, CancellationToken ct) =>
        FromSql(await registry.SchoolsAsync(Me, request, ct));

    /// <summary>Up to 20 switched-on schools of my area, by name (search in the name or the School ID).</summary>
    [HttpGet("picker")]
    [PermissionAccess]   // every role (the area is decided in SQL)
    public async Task<IActionResult> Picker([FromQuery, StringLength(100)] string? search, CancellationToken ct) =>
        FromSql(await registry.SchoolPickerAsync(Me, search, ct));

    [HttpGet("{schoolId:int}")]
    [PermissionAccess(Roles.Developer, Roles.SuperAdmin, Roles.Admin, Roles.Coordinator, Roles.Staff)]   // [25-12-2026] 038: + Staff (own school)
    public async Task<IActionResult> Get(int schoolId, CancellationToken ct) => FromSql(await registry.SchoolAsync(Me, schoolId, ct));

    [HttpPost]
    public async Task<IActionResult> Add([FromBody] SchoolSaveRequest request, CancellationToken ct) =>
        FromSql(await registry.SaveSchoolAsync(Me, null, request, Ip, ct), "School added.");

    [HttpPut("{schoolId:int}")]
    public async Task<IActionResult> Change(int schoolId, [FromBody] SchoolSaveRequest request, CancellationToken ct) =>
        FromSql(await registry.SaveSchoolAsync(Me, schoolId, request, Ip, ct), "Saved.");

    [HttpPut("{schoolId:int}/active")]
    public async Task<IActionResult> SetActive(int schoolId, [FromBody] SchoolActiveRequest request, CancellationToken ct) =>
        FromSql(await registry.SetSchoolActiveAsync(Me, schoolId, request.IsActive, Ip, ct),
                request.IsActive ? "Switched on." : "Switched off. No new students can be registered for it.");
}
