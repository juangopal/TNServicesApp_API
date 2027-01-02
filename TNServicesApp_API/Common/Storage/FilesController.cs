using Microsoft.AspNetCore.Authorization;   // [27-12-2026] - DataAnnotations, Cryptography, Text, RateLimiting, Net.Http.Headers (My files)
using Microsoft.AspNetCore.Mvc;
using TNServicesApp_API.Common.Http;
using TNServicesApp_API.Common.Security;

namespace TNServicesApp_API.Common.Storage;

/// <summary>
/// [16-12-2026] Every signed-in person's own files. Only this API talks to Zoho; the browser just gets OUR addresses:
///   img src="/api/files/{id}"            shows a picture
///   href="/api/files/{id}?download=true"  saves a file (ask /check first, so a problem becomes a message, not a broken page)
/// The folder comes from the sign-in token, so nobody can reach another person's files, whatever id they send.
/// Domain pages (e.g. a student's documents) get their own controller with their own permission checks.
/// [27-12-2026] "My files" removed (owner: "we don't need that open files UI and its things for this education service ... remove this options and its functionalities"):
/// its list, upload, check, open and delete routes are gone, with its own folder. Only the storage status stays here, at the
/// same address (the profile card's File storage row): photos, proofs, mark sheets and PDFs still use the storage through
/// their domain controllers.
/// </summary>
[Route("api/files")]
[Authorize]
public sealed class FilesController(StorageMonitor monitor, FileScanner scanner, IWebHostEnvironment env) : ApiControllerBase   // [27-12-2026] - storage (My files); [01-01-2027] + scanner
{
    /// <summary>Live server: administrators only. Development: every signed-in user, to make testing easy.</summary>
    [HttpGet("status")]
    public IActionResult Status() =>
        env.IsDevelopment() || Roles.Administrators.Contains(User.GetRole(), StringComparer.OrdinalIgnoreCase)
            ? Success(monitor.Current())
            : Failure(ErrorCodes.Forbidden);

    /// <summary>[01-01-2027] Group 1 point 3: the file check (Microsoft Defender) for the avatar menu, with the same rule.</summary>
    [HttpGet("safety")]
    public IActionResult Safety() =>
        env.IsDevelopment() || Roles.Administrators.Contains(User.GetRole(), StringComparer.OrdinalIgnoreCase)
            ? Success(scanner.Current())
            : Failure(ErrorCodes.Forbidden);
}
