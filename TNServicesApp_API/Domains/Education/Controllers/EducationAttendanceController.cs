using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;
using TNServicesApp_API.Common.Http;
using TNServicesApp_API.Common.Realtime;
using TNServicesApp_API.Common.Security;
using TNServicesApp_API.Domains.Education.Models;
using TNServicesApp_API.Domains.Education.Repositories;

namespace TNServicesApp_API.Domains.Education.Controllers;

/// <summary>
/// [26-12-2026] New (change 044; owner: "live attendance tracking in the ceremony attendance menu ... who are all have come to the
/// ceremony though invitation confirmed and who are all being absent ... there will be multiple gate officers to check. so make sure
/// data consistency across the request and response"). The gate on the Ceremony attendance page, TNS_SP_Attendance:
///   GET  board                            people present / expected and groups arrived, per 10th, 12th and school staff
///   GET  people?category=10|12|0&present= one row per person checked in (newest first) or not yet (absent)
///   GET  students/{id}, schools/{id}      one group's ticks (the student + family / the school's coming staff) + its version
///   POST students/{id}, schools/{id}      the gate's ticks for the whole group (a correction too), recorded with who and when
/// Who: Developer, Super Admin, Admin, Gate Officer; the people of confirmed invitations only. The procedure checks the version
/// under a lock: a second gate officer saving the same group gets ATTENDANCE_CHANGED and sees the first one's ticks. A save tells
/// every open page ("attendance"): the board, the lists and an open drawer refresh.
/// </summary>
[Route("api/education/attendance")]
[Authorize]
[DomainAccess(DomainCodes.Education)]
[PermissionAccess(Roles.Developer, Roles.SuperAdmin, Roles.Admin, Roles.GateOfficer)]
[NavPage("attendance")]   // [01-01-2027] change 054: refused when the Developer switched this page off for the role
public sealed class EducationAttendanceController(IEducationRegistryRepository registry, IRealtimeNotifier realtime) : ApiControllerBase
{
    private const int StudentGroup = 1, SchoolGroup = 2;   // TNS_SP_Attendance groupKind
    private int Me => User.GetAccountId() ?? 0;

    [HttpGet("board")]
    public async Task<IActionResult> Board(CancellationToken ct) => FromSql(await registry.AttendanceBoardAsync(Me, ct));

    /// <summary>category: 10, 12 or 0 (school staff); present: true = checked in, false = not yet (absent).</summary>
    [HttpGet("people")]
    public async Task<IActionResult> People([FromQuery] int category, [FromQuery] bool present, CancellationToken ct) =>
        category is 0 or 10 or 12 ? FromSql(await registry.AttendancePeopleAsync(Me, category, present, ct)) : Failure(ErrorCodes.InvalidInput);

    [HttpGet("students/{studentId:int:range(1,2147483647)}")]
    public async Task<IActionResult> Student(int studentId, CancellationToken ct) => FromSql(await registry.AttendanceGroupAsync(Me, StudentGroup, studentId, ct));

    [HttpGet("schools/{schoolId:int:range(1,2147483647)}")]
    public async Task<IActionResult> School(int schoolId, CancellationToken ct) => FromSql(await registry.AttendanceGroupAsync(Me, SchoolGroup, schoolId, ct));

    [HttpPost("students/{studentId:int:range(1,2147483647)}")]
    public Task<IActionResult> CheckStudent(int studentId, [FromBody] AttendanceCheckRequest r, CancellationToken ct) => CheckAsync(StudentGroup, studentId, r, ct);

    [HttpPost("schools/{schoolId:int:range(1,2147483647)}")]
    public Task<IActionResult> CheckSchool(int schoolId, [FromBody] AttendanceCheckRequest r, CancellationToken ct) => CheckAsync(SchoolGroup, schoolId, r, ct);

    /// <summary>The ticks saved (or nothing changed): every open page is told when something changed; the answer gives the new
    /// version and the counts, so the drawer of the one who saved needs no second request.</summary>
    private async Task<IActionResult> CheckAsync(int groupKind, int groupId, AttendanceCheckRequest r, CancellationToken ct)
    {
        var result = await registry.CheckInAsync(Me, groupKind, groupId, r, ClientInfo.GetIp(HttpContext), ct);
        if (!result.IsSuccess) return Failure(result.Code);
        int present = Number(result.Data, "present") ?? 0, people = Number(result.Data, "people") ?? 0;
        if (Number(result.Data, "changed") > 0)
            _ = realtime.ChangedAsync(DomainCodes.Education, new ChangedMessage("attendance", Number(result.Data, "schoolId"), Number(result.Data, "constituencyId"), Me));
        return Success(result.Data, present == people ? "Attendance saved: everyone is in." : $"Attendance saved: {present} of {people} checked in.");
    }

    private static int? Number(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.TryGetInt32(out var n) ? n : null;
}
