using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;   // [20-12-2026] photo uploads
using TNServicesApp_API.Common.Data;
using TNServicesApp_API.Common.Http;
using TNServicesApp_API.Common.Realtime;
using TNServicesApp_API.Common.Security;
using TNServicesApp_API.Common.Storage;   // [20-12-2026] PhotoStore
using TNServicesApp_API.Domains.Education.Models;
using TNServicesApp_API.Domains.Education.Repositories;

namespace TNServicesApp_API.Domains.Education.Controllers;

/// <summary>
/// [18-12-2026] New. User management (menu for Developer, Super Admin, Admin and Coordinator; Staff has none).
/// Who may see or change whom is decided inside the procedures (dbo.TNS_FN_ManageableUsers): Developer -> everyone below,
/// Super Admin -> Admin, Coordinator, Staff, Admin -> Coordinator, Staff, Coordinator -> Staff of their constituency.
/// Pages load once; who comes online or goes offline is PUSHED over the WebSocket (PresenceTracker), never asked again.
/// </summary>
[Route("api/education/users")]
[Authorize]
[DomainAccess(DomainCodes.Education)]
[PermissionAccess(Roles.Developer, Roles.SuperAdmin, Roles.Admin, Roles.Coordinator)]
[NavPage("users")]   // [01-01-2027] change 054: refused when the Developer switched this page off for the role
public sealed class EducationUsersController(IEducationUsersRepository users, IRealtimeNotifier realtime, PhotoStore photos) : ApiControllerBase
{
    private int Me => User.GetAccountId() ?? 0;   // [Authorize] makes sure it is there; 0 would be refused by every procedure
    private string? Ip => ClientInfo.GetIp(HttpContext);

    /// <summary>One page of people with their live state (search, filters, sort and paging in SQL).</summary>
    [HttpPost("list")]
    public async Task<IActionResult> List([FromBody] PagedRequest request, CancellationToken ct) =>
        FromSql(await users.ListAsync(Me, request, ct));

    /// <summary>Roles, districts, constituencies... (names for the screens; changes rarely).</summary>
    [HttpGet("lists")]
    public async Task<IActionResult> Lists(CancellationToken ct) => FromSql(await users.ListsAsync(ct));

    /// <summary>School picker for a Staff login (Developer: any school; Coordinator: own constituency).</summary>
    [HttpGet("schools")]
    public async Task<IActionResult> Schools([FromQuery, StringLength(100)] string? search, CancellationToken ct) =>
        FromSql(await users.SchoolsAsync(Me, search, ct));

    /// <summary>
    /// [28-12-2026] Change 053 (owner: "Add the max indication and restrict the role selection if it has reached the max
    /// limit of the respective role"): for each role I may give, the Developer's number (Settings > Accounts per role) and
    /// how many are switched on now, + the constituencies already at their Coordinator number. Read when the form opens
    /// (not kept: it changes with every account); the save checks again (TNS_INT_SP_RoleLimit).
    /// </summary>
    [HttpGet("role-room")]
    public async Task<IActionResult> RoleRoom(CancellationToken ct) => FromSql(await users.RoleRoomAsync(Me, ct));

    [HttpGet("{userId:int}")]
    public async Task<IActionResult> Get(int userId, CancellationToken ct) => FromSql(await users.GetAsync(Me, userId, ct));

    /// <summary>The person's online periods since 00:00 India time.</summary>
    [HttpGet("{userId:int}/today")]
    public async Task<IActionResult> Today(int userId, CancellationToken ct) => FromSql(await users.TodayAsync(Me, userId, ct));

    /// <summary>[23-12-2026] Change 024: the person's last 10 changes (who, when, old -> new), newest first.</summary>
    [HttpGet("{userId:int}/changes")]
    public async Task<IActionResult> Changes(int userId, CancellationToken ct) => FromSql(await users.ChangesAsync(Me, userId, ct));

    /// <summary>The person's sign-ins, newest first (one line per sign-in).</summary>
    [HttpGet("{userId:int}/sign-ins")]
    public async Task<IActionResult> SignIns(int userId, [FromQuery, Range(1, 10_000)] int page = 1,
                                             [FromQuery, Range(1, 50)] int pageSize = 20,
                                             [FromQuery, StringLength(60)] string? search = null, // [23-12-2026] same search as Profile
                                             CancellationToken ct = default) =>
        FromSql(await users.SignInsAsync(Me, userId, page, pageSize, search, ct));

    /// <summary>
    /// [20-12-2026] Now a form with the person's photo (required, owner: "a mandatory flow"). The photo is checked and
    /// stored first; if the account can't be saved (e.g. the e-mail already has one) that photo is removed again.
    /// </summary>
    /// [24-12-2026] change 031: + the Aadhaar proof (required): checked first, then photo and proof are stored (the proof
    /// encrypted); a refusal removes both again.
    [HttpPost]
    [EnableRateLimiting(RateLimitPolicies.Upload)]
    [RequestSizeLimit(ProofRules.MaxRequestBytes)]   // [24-12-2026] photo + proof
    [RequestFormLimits(MultipartBodyLengthLimit = ProofRules.MaxRequestBytes)]
    public async Task<IActionResult> Create([FromForm] UserSaveRequest request, CancellationToken ct)
    {
        if (request.Photo is null || request.PhotoSmall is null) return Failure(ErrorCodes.PhotoRequired);
        if (request.AadhaarProof is null) return Failure(ErrorCodes.AadhaarProofRequired);   // [24-12-2026] change 031
        var proofFile = ProofRules.Check(request.AadhaarProof);   // a wrong file is refused before any upload
        var photo = await photos.SaveAsync(DomainCodes.Education, Me, request.Photo, request.PhotoSmall, ct);
        var proof = await SaveProofAsync(proofFile, [photo.StorageKey], ct);
        return FromSql(await photos.RecordAsync([photo.StorageKey, proof?.StorageKey], () => users.CreateAsync(Me, request, photo, proof, Ip, ct)),
                       "Account created. The password was sent to their e-mail.");
    }

    /// <summary>[20-12-2026] Now a form: a new photo may come with the details (it never signs the person out).</summary>
    [HttpPut("{userId:int}")]
    [EnableRateLimiting(RateLimitPolicies.Upload)]
    [RequestSizeLimit(ProofRules.MaxRequestBytes)]   // [24-12-2026] photo + proof
    [RequestFormLimits(MultipartBodyLengthLimit = ProofRules.MaxRequestBytes)]
    public async Task<IActionResult> Update(int userId, [FromForm] UserSaveRequest request, CancellationToken ct)
    {
        var proofFile = request.AadhaarProof is null ? default : ProofRules.Check(request.AadhaarProof);   // [24-12-2026] change 031
        var photo = request.Photo is null && request.PhotoSmall is null ? null
            : await photos.SaveAsync(DomainCodes.Education, Me, request.Photo, request.PhotoSmall, ct);
        var proof = await SaveProofAsync(proofFile, [photo?.StorageKey], ct);
        // [18-12-2026] a new role / e-mail / area signs the person out at once, with that reason (change 017)
        return await DoneAsync(await photos.RecordAsync([photo?.StorageKey, proof?.StorageKey], () => users.UpdateAsync(Me, userId, request, photo, proof, Ip, ct)),
                               "Saved.", ErrorCodes.SessionAccountChanged);
    }

    /// <summary>[24-12-2026] change 031: stores a checked proof (encrypted); if that fails, the files just stored go again.</summary>
    private async Task<SecretFile?> SaveProofAsync((byte[] Bytes, string ContentType, string FileName) file, string?[] stored, CancellationToken ct)
    {
        if (file.Bytes is null) return null;
        try { return await photos.SaveSecretAsync(DomainCodes.Education, Me, file.FileName, file.ContentType, file.Bytes, ct); }
        catch { photos.RemoveAll(stored); throw; }
    }

    [HttpPut("{userId:int}/active")]
    public async Task<IActionResult> SetActive(int userId, [FromBody] UserActiveRequest request, CancellationToken ct) =>
        await DoneAsync(await users.SetActiveAsync(Me, userId, request, Ip, ct),
                        request.IsActive ? "Switched on. They can sign in again." : "Switched off. They were signed out.");

    [HttpPost("{userId:int}/new-password")]
    public async Task<IActionResult> NewPassword(int userId, CancellationToken ct) =>
        await DoneAsync(await users.NewPasswordAsync(Me, userId, Ip, ct), "A new password was sent to their e-mail. They were signed out.");

    [HttpPost("{userId:int}/sign-out")]
    public async Task<IActionResult> SignOutEverywhere(int userId, CancellationToken ct) =>
        await DoneAsync(await users.SignOutAsync(Me, userId, Ip, ct), "Signed out everywhere.");

    /// <summary>
    /// After a change: the sessions it ended are closed live (their open tabs are told why), then a short answer.
    /// </summary>
    private async Task<IActionResult> DoneAsync(SqlResult<JsonElement> result, string message, string endCode = ErrorCodes.SessionRevoked)
    {
        if (!result.IsSuccess) return Failure(result.Code);
        if (result.Data.ValueKind == JsonValueKind.Object && result.Data.TryGetProperty("endedSessionIds", out var ids))
            await realtime.SessionsEndedAsync(ids.EnumerateArray().Select(x => x.GetGuid()).ToArray(), endCode);
        return Success(message);
    }
}
