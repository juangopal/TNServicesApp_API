using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TNServicesApp_API.Common.Http;
using TNServicesApp_API.Common.Security;
using TNServicesApp_API.Common.Storage;
using TNServicesApp_API.Domains.Education.Models;
using TNServicesApp_API.Domains.Education.Repositories;

namespace TNServicesApp_API.Domains.Education.Controllers;

/// <summary>
/// [20-12-2026] New. The Profile page (owner: a "Profile" menu for every account): my details, my photo, my name and
/// mobile, my sign-ins. EVERY role, Staff too. Always the signed-in person's own record: the id comes from the sign-in,
/// never from the browser. The password is changed through /api/auth/password/change (shared by every service).
/// </summary>
[Route("api/education/me")]
[Authorize]
[DomainAccess(DomainCodes.Education)]
public sealed class EducationProfileController(IEducationUsersRepository users, PhotoStore photos) : ApiControllerBase
{
    private int Me => User.GetAccountId() ?? 0;   // [Authorize] makes sure it is there; 0 would be refused by every procedure
    private string? Ip => ClientInfo.GetIp(HttpContext);

    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct) => FromSql(await users.MeAsync(Me, ct));

    /// <summary>My name and mobile (the e-mail is changed only by the person above me).
    /// [24-12-2026] change 031: a form now, with my Aadhaar proof when it is needed or replaced (stored encrypted first; a
    /// refusal removes it again; the one it replaces is removed after the save).</summary>
    [HttpPut]
    [EnableRateLimiting(RateLimitPolicies.Upload)]
    [RequestSizeLimit(ProofRules.MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = ProofRules.MaxRequestBytes)]
    public async Task<IActionResult> Update([FromForm] MeUpdateRequest request, CancellationToken ct)
    {
        SecretFile? proof = null;
        if (request.AadhaarProof is not null)
        {
            var (bytes, type, name) = ProofRules.Check(request.AadhaarProof);   // a wrong file is refused before the upload
            proof = await photos.SaveSecretAsync(DomainCodes.Education, Me, name, type, bytes, ct);
        }
        return FromSql(await photos.RecordAsync([proof?.StorageKey], () => users.MeUpdateAsync(Me, request, proof, Ip, ct)), "Your details were saved.");
    }

    /// <summary>My photo: checked and stored, then recorded; the one it replaces is removed from storage.</summary>
    [HttpPut("photo")]
    [EnableRateLimiting(RateLimitPolicies.Upload)]
    [RequestSizeLimit(PhotoRules.MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = PhotoRules.MaxRequestBytes)]
    public async Task<IActionResult> Photo([FromForm] PhotoRequest request, CancellationToken ct)
    {
        if (request.Photo is null || request.PhotoSmall is null) return Failure(ErrorCodes.PhotoRequired);
        var photo = await photos.SaveAsync(DomainCodes.Education, Me, request.Photo, request.PhotoSmall, ct);
        return FromSql(await photos.RecordAsync(photo, () => users.MePhotoAsync(Me, photo, Ip, ct)), "Your photo was changed.");
    }

    /// <summary>[02-01-2027] Change 058 (owner: "Let this option be saved in the user profile ... no data must be stored in the
    /// browser"): my light / dark theme, kept with my account; GET above gives it back (theme) at every sign-in.</summary>
    [HttpPut("theme")]
    public async Task<IActionResult> Theme([FromBody] MeThemeRequest request, CancellationToken ct) =>
        FromSql(await users.MeThemeAsync(Me, request.Theme, ct));

    /// <summary>My sign-ins, newest first (one line per sign-in).</summary>
    [HttpGet("sign-ins")]
    public async Task<IActionResult> SignIns([FromQuery, Range(1, 10_000)] int page = 1, [FromQuery, Range(1, 50)] int pageSize = 20,
                                             [FromQuery, StringLength(60)] string? search = null, // [23-12-2026] owner: search my sign-ins
                                             CancellationToken ct = default) =>
        FromSql(await users.SignInsAsync(Me, Me, page, pageSize, search, ct));

    /// <summary>[23-12-2026] Change 024: my last 10 changes (who changed my account, when, old -> new).</summary>
    [HttpGet("changes")]
    public async Task<IActionResult> Changes(CancellationToken ct) => FromSql(await users.ChangesAsync(Me, Me, ct));
}
