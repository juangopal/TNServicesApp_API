using Microsoft.AspNetCore.Mvc;
using System.Text.Json;
using TNServicesApp_API.Common.Auth;
using TNServicesApp_API.Common.Data;
using TNServicesApp_API.Common.Http;
using TNServicesApp_API.Common.Mail;
using TNServicesApp_API.Common.Realtime;
using TNServicesApp_API.Common.Security;
using TNServicesApp_API.Common.Storage;
using TNServicesApp_API.Domains.Education.Documents;
using TNServicesApp_API.Domains.Education.Models;
using TNServicesApp_API.Domains.Education.Repositories;

namespace TNServicesApp_API.Domains.Education.Controllers;

/// <summary>
/// [25-12-2026] New (change 038; owner: "follow the same procedure for staff members ... like students and family members we did"):
/// what the two ceremony-invitation controllers share, written once (was inside EducationStudentsController):
///   - a person who comes (a family member, a school's staff member): the e-mail code mailed, checked (Verify) and proven again
///     on Save, the photo stored before the save and removed again when the database refuses it, the live update
///   - the invitation: the PDF's photos read at once, a new random pass code tried up to 3 times when it is taken
///   - the daily upload limit (Settings page), Me, the caller's address
/// Each controller keeps its own routes and roles; the procedures (TNS_019, TNS_020) decide who may do what, and when.
/// </summary>
public abstract class CeremonyControllerBase(IEducationRegistryRepository registry, PhotoStore photos, IRealtimeNotifier realtime,
                                             MailOutbox outbox, MailHeadings headings, AuthStore auth, MailMonitor mailMonitor, DataCrypto crypto)   // [27-12-2026] + headings
    : ApiControllerBase
{
    private const int DefaultFilesPerDay = 200;   // [21-12-2026] used only when the Settings page's limit can't be read

    protected int Me => User.GetAccountId() ?? 0;
    protected string? Ip => ClientInfo.GetIp(HttpContext);
    // the services the controllers use themselves (one copy: a derived controller never keeps its own)
    protected IEducationRegistryRepository Registry => registry;
    protected PhotoStore Photos => photos;
    protected MailOutbox Outbox => outbox;
    /// <summary>[27-12-2026] The heading of a ceremony's mails: Government of Tamil Nadu / Education Services / the ceremony.</summary>
    protected MailHeading Heading(string ceremony) => headings.For(DomainCodes.Education, ceremony);

    /// <summary>[25-12-2026] Change 035: a 6-digit code to the e-mail before it is saved. The procedure checks the list may change,
    /// one e-mail per list and the hourly limit; the code's fingerprint covers the address, so it proves exactly that one. No code
    /// is made while the mail service refuses us (it could not arrive). template: the mail; create: the procedure's email-code.</summary>
    protected async Task<IActionResult> SendEmailCodeAsync(FamilyEmailCodeRequest r, Func<MailHeading, string?, string, int, string, string, MailContent> template,   // [27-12-2026] + the heading
                                                           Func<string, string?, Guid, string, MailPacket, Task<SqlResult<JsonElement>>> create, CancellationToken ct)
    {
        if (!await mailMonitor.CanSendAsync()) return Failure(ErrorCodes.MailUnavailable);
        var me = await auth.FindByIdAsync(DomainCodes.Education, Me, withHash: false, ct);
        if (me.Data is not { } a) return Failure(me.IsSuccess ? ErrorCodes.NotFound : me.Code);
        var minutes = (await auth.CodeRulesAsync(DomainCodes.Education, ct)).Data?.Minutes ?? 10;   // the mail says how long it works
        var email = r.Email.Trim().ToLowerInvariant();
        var name = string.IsNullOrWhiteSpace(r.Name) ? null : r.Name.Trim();
        var challengeId = Guid.NewGuid();
        var code = AuthService.NewCode();
        var heading = await headings.ForAsync(DomainCodes.Education, ct);   // [27-12-2026] the current ceremony on top
        var created = await create(email, name, challengeId, EmailCodeHash(challengeId, code, email), outbox.Pack(template(heading, name, code, minutes, a.Name, a.Role)));
        if (!created.IsSuccess) return Failure(created.Code == ErrorCodes.RateLimited ? ErrorCodes.CodeLimit : created.Code);
        outbox.Wake();   // the code goes out now
        return Success(new { challengeId, minutes = Number(created.Data, "minutes") ?? minutes, maxTries = Number(created.Data, "maxTries") },
                       $"We've e-mailed a 6-digit code to {AuthService.MaskEmail(email)}.");
    }

    /// <summary>[25-12-2026] Change 035: the Verify button: the code is checked now (wrong tries count); Save checks it again and the
    /// procedure uses it up within 30 minutes. Nothing is saved here.</summary>
    protected async Task<IActionResult> VerifyEmailCodeAsync(FamilyEmailVerifyRequest r, string purpose, string invalidCode, CancellationToken ct) =>
        (await ProveEmailCodeAsync(r.ChallengeId, r.Code, r.Email, purpose, invalidCode, ct)).Failed
        ?? Success(new { verified = true }, "E-mail verified. Press Save changes to keep it.");

    /// <summary>[25-12-2026] Change 035/038: save one person who comes. A code for a new / changed e-mail is proven first (wrong
    /// tries count), before any photo is uploaded; then the photo is stored (the daily limit counts it) and the save runs; a
    /// refused save removes the new photo, a done one the replaced photo (data.oldStorageKeys). kind: the live update's name.</summary>
    protected async Task<IActionResult> SavePersonAsync(CeremonyPersonSaveRequest r, string folder, string purpose, string invalidCode, string kind,
                                                        string message, Func<PhotoFile?, string?, Task<SqlResult<JsonElement>>> save, CancellationToken ct)
    {
        string? emailHash = null;
        if (r.EmailChallengeId is { } challengeId && r.EmailCode is { } code && !string.IsNullOrWhiteSpace(r.Email))
        {
            var (failed, hash) = await ProveEmailCodeAsync(challengeId, code, r.Email, purpose, invalidCode, ct);
            if (failed is not null) return failed;
            emailHash = hash;
        }
        var photo = r.Photo is null && r.PhotoSmall is null ? null
            : await photos.SaveAsync(folder, await FilesPerDayAsync(ct), Me, r.Photo, r.PhotoSmall, ct);
        return PersonChanged(await photos.RecordAsync(photo, () => save(photo, emailHash)), kind, invalidCode, message);
    }

    /// <summary>[25-12-2026] Remove one person who comes: their photo is removed from storage too (data.oldStorageKeys).</summary>
    protected async Task<IActionResult> RemovePersonAsync(Func<Task<SqlResult<JsonElement>>> remove, string kind, string message) =>
        PersonChanged(await photos.RecordAsync([], remove), kind, ErrorCodes.CodeInvalid, message);

    /// <summary>[24-12-2026] A saved change: open drawers of this area reload it (numbers only). The procedure's AUTH_CODE_INVALID
    /// on a save = no usable code for this address (invalidCode: the plain words of that list).</summary>
    private IActionResult PersonChanged(SqlResult<JsonElement> result, string kind, string invalidCode, string message)
    {
        if (!result.IsSuccess) return Failure(result.Code == ErrorCodes.CodeInvalid ? invalidCode : result.Code);
        Changed(kind, result.Data);
        return Success(new { memberId = Number(result.Data, "memberId") }, message);   // never where the photo is kept
    }

    /// <summary>[26-12-2026] Change 041: a pop-up for the people the procedure names in notifyUserIds (the Coordinator who checks a
    /// registration; the school's Staff once it is approved or rejected); nobody named = nobody told. Never blocks the answer.</summary>
    protected void Tell(JsonElement data, string type, string title, string body)
    {
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("notifyUserIds", out var ids) || ids.ValueKind != JsonValueKind.Array) return;
        var message = new NotificationMessage(type, title, body, DateTime.UtcNow, new { studentId = Number(data, "studentId") });
        foreach (var id in ids.EnumerateArray())
            _ = realtime.NotifyUserAsync(DomainCodes.Education, id.GetInt32().ToString(System.Globalization.CultureInfo.InvariantCulture), message);
    }

    /// <summary>[26-12-2026] Change 041: "Name (10th)" for a pop-up.</summary>
    protected static string Who(JsonElement data) =>
        $"{(data.TryGetProperty("name", out var n) ? n.GetString() : "A student")} ({Number(data, "standard")}th)";

    /// <summary>[21-12-2026] The live update to every open page of the area (never blocks the answer).</summary>
    protected void Changed(string kind, JsonElement data) =>
        _ = realtime.ChangedAsync(DomainCodes.Education, new ChangedMessage(kind, Number(data, "schoolId"), Number(data, "constituencyId"), Me,
                                                                            Number(data, "homeConstituencyId")));

    /// <summary>[25-12-2026] Change 034: a new random pass code, tried up to 3 times when it is taken (PASS_CODE_TAKEN, dbo.PassCodes);
    /// a send again or a mail that could not be sent keeps the stored one.</summary>
    protected static async Task<SqlResult<JsonElement>> WithPassCodeAsync(string? stored, Func<string, Task<SqlResult<JsonElement>>> send)
    {
        for (var attempt = 1; ; attempt++)
        {
            var result = await send(stored ?? InvitationPdf.NewPassCode());
            if (result.Code != ErrorCodes.PassCodeTaken || stored is not null || attempt >= 3) return result;
        }
    }

    /// <summary>[25-12-2026] Change 035: every photo the PDF shows, read at once; null when storage can't be read (one missing photo
    /// stops it: the gate checks faces).</summary>
    protected async Task<Dictionary<string, byte[]>?> PhotosAsync(IEnumerable<string?> keys, CancellationToken ct)
    {
        try { return (await Task.WhenAll(keys.OfType<string>().Distinct().Select(async k => (k, bytes: await photos.OpenAsync(k, ct))))).ToDictionary(p => p.k, p => p.bytes); }
        catch (StorageException) { return null; }
    }

    /// <summary>[21-12-2026] The daily upload limit from the kept lists (TNS_010 'all' -> uploads): switched off = no limit.</summary>
    protected async Task<int> FilesPerDayAsync(CancellationToken ct)
    {
        var lists = await registry.ListsAsync(ct);
        if (lists.IsSuccess && lists.Data.ValueKind == JsonValueKind.Object && lists.Data.TryGetProperty("uploads", out var u) && u.ValueKind == JsonValueKind.Object)
        {
            if (Number(u, "limitOn") == 0) return int.MaxValue;
            if (Number(u, "perDay") is int n and > 0) return n;
        }
        return DefaultFilesPerDay;
    }

    protected static int? Number(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.TryGetInt32(out var n) ? n : null;

    /// <summary>[25-12-2026] Change 035: TNS_008 code-check with the address-bound fingerprint, then the code must be this person's
    /// code for this purpose (family-email / staff-email). Failed = the answer to give; else the hash the save sends.</summary>
    private async Task<(IActionResult? Failed, string Hash)> ProveEmailCodeAsync(Guid challengeId, string code, string email, string purpose,
                                                                                string invalidCode, CancellationToken ct)
    {
        var hash = EmailCodeHash(challengeId, code, email);
        var check = await auth.CheckCodeAsync(DomainCodes.Education, challengeId, hash, ct);
        if (!check.IsSuccess)
            return (check.Code switch
            {
                ErrorCodes.CodeWrong => Failure(check.Code, ErrorCodes.CodeWrongMessage(check.Data?.TriesLeft)),
                ErrorCodes.CodeInvalid => Failure(invalidCode),
                _ => Failure(check.Code)
            }, hash);
        return check.Data is { } c && c.UserId == Me && c.Purpose == purpose ? (null, hash) : (Failure(invalidCode), hash);
    }

    /// <summary>[25-12-2026] Change 035: the code's fingerprint covers the address, so a code proves exactly the e-mail it went to.</summary>
    private string EmailCodeHash(Guid challengeId, string code, string email) => crypto.CodeHash(challengeId, $"{code}:{email.Trim().ToLowerInvariant()}");
}
