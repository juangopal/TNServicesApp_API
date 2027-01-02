using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TNServicesApp_API.Common.Http;
using TNServicesApp_API.Common.Security;
using TNServicesApp_API.Common.Storage;
using TNServicesApp_API.Domains.Education.Repositories;

namespace TNServicesApp_API.Domains.Education.Controllers;

/// <summary>
/// [20-12-2026] New. People's photos for img src (every role). dbo.TNS_SP_Files decides who may see one: the person
/// and the people who manage them; anyone else gets "not found", so nobody learns that a photo exists.
/// [20-12-2026] Change 021: also students' photos (the same two sizes) and mark sheets (a PDF, shown in the browser's
/// own viewer; streamed from Zoho, not kept in memory), for those who may see the student's school.
///   /api/education/files/{id}/small  128 px, straight from the database (tables, avatars): no Zoho download at all
///   /api/education/files/{id}        512 px, from Zoho the first time, then from this server's memory (PhotoStore)
/// The app builds these addresses with apiUrl(), which adds this tab's key (?tk=, TabKey.cs).
/// [24-12-2026] Change 031: a role member's Aadhaar proof (kind 4): a photo or PDF, decrypted here for the person and those who
/// manage them (TNS_SP_Files decides and logs every opening); never cached by the browser.
/// </summary>
[Route("api/education/files")]
[Authorize]
[DomainAccess(DomainCodes.Education)]
public sealed class EducationFilesController(IEducationUsersRepository users, PhotoStore photos) : ApiControllerBase
{
    private const int MarkSheet = 3, AadhaarProof = 4, StudentProof = 6;   // [01-01-2027] change 056: 6 a student's Aadhaar proof (encrypted, as 4)
    private const int ApprovalLetter = 7;   // [02-01-2027] change 059: a ceremony's approval letter (encrypted; Developer, Super Admin)
    // [20-12-2026] dbo.FileKinds: 1 own photo, 2 student photo, 3 mark sheet; [24-12-2026] 4 Aadhaar proof
    private int Me => User.GetAccountId() ?? 0;

    [HttpGet("{fileId:long}")]
    public Task<IActionResult> Photo(long fileId, CancellationToken ct) => SendAsync(fileId, small: false, ct);

    [HttpGet("{fileId:long}/small")]
    public Task<IActionResult> Small(long fileId, CancellationToken ct) => SendAsync(fileId, small: true, ct);

    private async Task<IActionResult> SendAsync(long fileId, bool small, CancellationToken ct)
    {
        var found = await users.PhotoAsync(Me, fileId, small, ClientInfo.GetIp(HttpContext), ct);   // [24-12-2026] + ip (the opening is logged)
        if (!found.IsSuccess) return Failure(found.Code);

        // [24-12-2026] change 031: an Aadhaar proof, decrypted; personal data: never kept by the browser or this server
        if (found.Data.GetProperty("kind").GetInt32() is AadhaarProof or StudentProof or ApprovalLetter)   // [01-01-2027] + a student's (056); [02-01-2027] + the letter (059)
        {
            if (small) return Failure(ErrorCodes.FileNotFound);
            var type = found.Data.GetProperty("contentType").GetString()!;
            var card = await photos.OpenSecretAsync(found.Data.GetProperty("storageKey").GetString()!, ct);
            Response.Headers.CacheControl = "no-store";
            Response.Headers.ContentDisposition = $"inline; filename=\"{found.Data.GetProperty("fileName").GetString()}\"";
            return File(card, type);
        }

        // [20-12-2026] a mark sheet: no small copy; sent on as it comes from Zoho
        if (found.Data.GetProperty("kind").GetInt32() == MarkSheet)
        {
            if (small) return Failure(ErrorCodes.FileNotFound);
            var pdf = await photos.OpenStreamAsync(found.Data.GetProperty("storageKey").GetString()!, ct);
            Response.Headers.CacheControl = "private, max-age=31536000, immutable";
            Response.Headers.ContentDisposition = "inline; filename=\"mark-sheet.pdf\"";
            return File(pdf.Content, PdfRules.ContentType);   // closes the stream when sent
        }

        byte[] bytes;
        if (!small) bytes = await photos.OpenAsync(found.Data.GetProperty("storageKey").GetString()!, ct);
        else if (found.Data.TryGetProperty("thumbnail", out var thumb)) bytes = thumb.GetBytesFromBase64();
        else return Failure(ErrorCodes.FileNotFound);   // a photo row without its small copy (never made by this API)

        // A photo never changes (a new one gets a new number) and the address carries this tab's own key, which no other
        // sign-in has: the browser may keep it and needn't ask again during this sign-in. After sign-out, a new sign-in
        // has a new key = a new address, so a cached copy is never shown to the next person.
        Response.Headers.CacheControl = "private, max-age=31536000, immutable";
        return File(bytes, PhotoRules.ContentType);
    }
}
