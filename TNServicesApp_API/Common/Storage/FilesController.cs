using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Net.Http.Headers;
using TNServicesApp_API.Common.Http;
using TNServicesApp_API.Common.Security;

namespace TNServicesApp_API.Common.Storage;

/// <summary>
/// [16-12-2026] Every signed-in person's own files. Only this API talks to Zoho; the browser just gets OUR addresses:
///   img src="/api/files/{id}"            shows a picture
///   href="/api/files/{id}?download=true"  saves a file (ask /check first, so a problem becomes a message, not a broken page)
/// The folder comes from the sign-in token, so nobody can reach another person's files, whatever id they send.
/// Domain pages (e.g. a student's documents) get their own controller with their own permission checks.
/// </summary>
[Route("api/files")]
[Authorize]
public sealed class FilesController(IFileStorage storage, StorageMonitor monitor, IWebHostEnvironment env) : ApiControllerBase
{
    /// <summary>The person's e-mail is hashed: no personal data in Zoho's addresses and logs.</summary>
    private string MyFolder => $"{User.GetDomain()}/staff/{Hash(User.GetUserId()!)}/";

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct) => Success(await storage.ListAsync(MyFolder, ct));

    [HttpPost]
    [EnableRateLimiting(RateLimitPolicies.Upload)]
    [RequestSizeLimit(FileRules.MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = FileRules.MaxRequestBytes)]
    public async Task<IActionResult> Upload([Required(ErrorMessage = "Please choose a file.")] IFormFile file, CancellationToken ct) =>
        Success(await storage.SaveAsync(MyFolder, file, ct), "File uploaded.");

    /// <summary>Is the file there, and may it be downloaded now? Uses up no download.</summary>
    [HttpGet("{id}/check")]
    public async Task<IActionResult> Check(string id, CancellationToken ct)
    {
        await storage.CheckDownloadAsync(MyFolder, id, ct);
        return Success("Ready.");
    }

    /// <summary>Pictures can be shown; everything else is always "save file", so a harmful file can't run as a page of ours.</summary>
    [HttpGet("{id}")]
    public async Task<IActionResult> Open(string id, [FromQuery] bool download, CancellationToken ct)
    {
        // A file never changes, so a picture the browser still has needs no second download from Zoho. The sign-in is checked
        // each time (no-cache), and the tag contains the person's folder: the next user of this browser can't see it.
        var tag = new EntityTagHeaderValue($"\"{Hash(MyFolder + id)}\"");
        var show = !download && StoredFile.FromId(id) is { IsPicture: true };
        if (show && Request.GetTypedHeaders().IfNoneMatch.Any(t => t.Compare(tag, useStrongComparison: false)))
        {
            AllowPrivateCopy(tag);
            return StatusCode(StatusCodes.Status304NotModified);
        }

        var file = await storage.OpenAsync(MyFolder, id, ct);
        Response.ContentLength = file.Length;
        if (!show) return File(file.Content, file.ContentType, file.Name);   // with a name = "save file"

        AllowPrivateCopy(tag);
        return File(file.Content, file.ContentType);
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(string id, CancellationToken ct)
    {
        await storage.DeleteAsync(MyFolder, id, ct);
        return Success("File deleted.");
    }

    /// <summary>Live server: administrators only. Development: every signed-in user, to make testing easy.</summary>
    [HttpGet("status")]
    public IActionResult Status() =>
        env.IsDevelopment() || Roles.Administrators.Contains(User.GetRole(), StringComparer.OrdinalIgnoreCase)
            ? Success(monitor.Current())
            : Failure(ErrorCodes.Forbidden);

    private void AllowPrivateCopy(EntityTagHeaderValue tag)
    {
        Response.Headers.CacheControl = "private, no-cache";
        Response.Headers.ETag = tag.ToString();
    }

    private static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..32];
}
