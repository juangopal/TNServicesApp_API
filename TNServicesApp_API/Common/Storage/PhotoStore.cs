using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using TNServicesApp_API.Common.Data;
using TNServicesApp_API.Common.Http;
using TNServicesApp_API.Common.Security;   // [24-12-2026] change 031: DataCrypto (encrypted documents)

namespace TNServicesApp_API.Common.Storage;

/// <summary>[20-12-2026] New. A stored photo as the database records it (TNS_INT_SP_SavePhoto); Thumbnail = the small copy, base64.</summary>
public sealed record PhotoFile(string StorageKey, string FileName, string ContentType, int SizeBytes, string Thumbnail);

/// <summary>[20-12-2026] New. A stored PDF (a student's mark sheet, change 021) as the database records it.</summary>
public sealed record PdfFile(string StorageKey, string FileName, string ContentType, int SizeBytes);

/// <summary>[24-12-2026] New (change 031). A stored ENCRYPTED document (an Aadhaar proof): its type is the original one, its size the stored one.</summary>
public sealed record SecretFile(string StorageKey, string FileName, string ContentType, int SizeBytes);

/// <summary>
/// [20-12-2026] New. People's photos for every domain (user photos, and since change 021 student photos and mark sheets
/// as PDFs: each in its own folder with its own daily count), on top of IFileStorage.
///   Save:   both parts are checked and cleaned (PhotoRules) BEFORE anything goes to Zoho; only the big one is uploaded,
///           the small copy goes to the database with the record.
///   Open:   the big one, kept in this server's memory after the first time (at most 32 MB; unused ones leave first). A
///           photo never changes, so asking Zoho again would only cost time and one of the free downloads.
///   Remove: a replaced photo, in the background after the database recorded the new one. A failure is only logged: the
///           row is already marked deleted, so nobody can open the old one.
///   Limit:  30 photos a day per person. Zoho's free plan has 1,000 uploads a month for everyone together; without this,
///           one account could use them all up in an hour. [20-12-2026] Student files: the caller's own number per folder.
///   PDFs:   checked by the caller first (PdfRules); opened as a stream each time (up to 2 MB: not kept in memory).
/// The caller decides who may see or change whom (the domain's procedures); places come from the database, never the browser.
/// </summary>
/// [01-01-2027] Group 1 point 3: every file is checked by Microsoft Defender (FileScanner) after its own rules and before it
/// counts or goes to Zoho: an unsafe file, or one that can't be checked, is never stored.
public sealed class PhotoStore(IFileStorage storage, IMemoryCache counts, DataCrypto crypto, FileScanner scanner, ILogger<PhotoStore> logger) : IDisposable   // [24-12-2026] + crypto; [01-01-2027] + scanner
{
    /// <summary>
    /// [24-12-2026] change 031 (owner: "these folders must be there as standard sections"): every domain keeps its files in
    /// three sections: {domain}/role-members/ (photos, aadhaar; [27-12-2026] files = My files, removed), {domain}/students/ (photos, marks) and
    /// {domain}/family/ (photos). The role members' part is built here, in one place.
    /// </summary>
    public static string MembersFolder(string domain, string part) => $"{domain}/role-members/{part}/";
    private const string FileName = "photo.jpg";
    private const int PerPersonPerDay = 30;
    private static readonly TimeSpan KeepUnused = TimeSpan.FromHours(6);
    private readonly MemoryCache _cache = new(new MemoryCacheOptions { SizeLimit = 32 * 1024 * 1024 });   // Size = bytes

    /// <param name="actor">The signed-in person (their daily count).</param>
    public Task<PhotoFile> SaveAsync(string domain, int actor, IFormFile? photo, IFormFile? small, CancellationToken ct) =>
        SaveAsync(MembersFolder(domain, "photos"), PerPersonPerDay, actor, photo, small, ct);   // [20-12-2026] one place for both; [24-12-2026] the role-members section

    /// <summary>[20-12-2026] A photo in another folder (e.g. "education/students/photos/"), with that folder's daily count.</summary>
    public async Task<PhotoFile> SaveAsync(string folder, int perDay, int actor, IFormFile? photo, IFormFile? small, CancellationToken ct)
    {
        var big = PhotoRules.Clean(photo, PhotoRules.Size, PhotoRules.MaxBytes);
        var thumb = PhotoRules.Clean(small, PhotoRules.SmallSize, PhotoRules.MaxSmallBytes);
        scanner.Check(big, FileName, folder, actor);   // [01-01-2027] point 3: both copies, before they count or leave
        scanner.Check(thumb, FileName, folder, actor);
        Count(folder, actor, perDay);   // after the checks: a refused file doesn't count
        var saved = await storage.SaveAsync(folder, FileName, PhotoRules.ContentType, big, ct);
        Keep(folder + saved.Id, big);   // whoever opens it next gets it without a download
        return new(folder + saved.Id, FileName, PhotoRules.ContentType, big.Length, Convert.ToBase64String(thumb));
    }

    /// <summary>[20-12-2026] A PDF the caller has checked (PdfRules.Check), with the folder's daily count.</summary>
    public async Task<PdfFile> SavePdfAsync(string folder, int perDay, int actor, string fileName, byte[] pdf, CancellationToken ct)
    {
        scanner.Check(pdf, fileName, folder, actor);   // [01-01-2027] point 3
        Count(folder, actor, perDay);
        var saved = await storage.SaveAsync(folder, fileName, PdfRules.ContentType, pdf, ct);
        return new(folder + saved.Id, fileName, PdfRules.ContentType, pdf.Length);
    }

    /// <summary>
    /// [24-12-2026] New (change 031). A role member's document (ProofRules.Check), ENCRYPTED before it leaves this server, in
    /// {domain}/role-members/aadhaar/ with the person's daily count. Zoho only ever holds the encrypted bytes.
    /// </summary>
    public Task<SecretFile> SaveSecretAsync(string domain, int actor, string fileName, string contentType, byte[] plain, CancellationToken ct) =>
        SaveSecretAsync(MembersFolder(domain, "aadhaar"), PerPersonPerDay, actor, fileName, contentType, plain, ct);

    /// <summary>[01-01-2027] Change 056: the same in another folder with that folder's daily count (a student's Aadhaar proof).</summary>
    public async Task<SecretFile> SaveSecretAsync(string folder, int perDay, int actor, string fileName, string contentType, byte[] plain, CancellationToken ct)
    {
        scanner.Check(plain, fileName, folder, actor);   // [01-01-2027] point 3: the plain file, before it is encrypted
        Count(folder, actor, perDay);
        var sealedBytes = crypto.Encrypt(plain);
        var saved = await storage.SaveAsync(folder, fileName, "application/octet-stream", sealedBytes, ct);
        return new(folder + saved.Id, fileName, contentType, sealedBytes.Length);
    }

    /// <summary>[24-12-2026] change 031: an encrypted document, opened (never kept in memory: it is personal data).</summary>
    public async Task<byte[]> OpenSecretAsync(string storageKey, CancellationToken ct)
    {
        var (folder, id) = Split(storageKey);
        var file = await storage.OpenAsync(folder, id, ct);
        await using (file.Content)
            return crypto.Decrypt(await ReadAsync(file.Content, ProofRules.MaxBytes + 64, ct))
                   ?? throw new StorageException(ErrorCodes.FileNotFound, "A stored document can't be opened with this server's key.");
    }

    /// <summary>[20-12-2026] A stored PDF as a stream straight from storage (the caller sends it on and closes it).</summary>
    public Task<FileDownload> OpenStreamAsync(string storageKey, CancellationToken ct)
    {
        var (folder, id) = Split(storageKey);
        return storage.OpenAsync(folder, id, ct);
    }

    public async Task<byte[]> OpenAsync(string storageKey, CancellationToken ct)
    {
        if (_cache.TryGetValue(storageKey, out byte[]? kept)) return kept!;
        var (folder, id) = Split(storageKey);
        var file = await storage.OpenAsync(folder, id, ct);
        await using (file.Content)
        {
            var bytes = await ReadAsync(file.Content, PhotoRules.MaxBytes, ct);
            Keep(storageKey, bytes);
            return bytes;
        }
    }

    /// <summary>Starts the removal and returns at once (the person's answer doesn't wait for Zoho).</summary>
    public void RemoveLater(string? storageKey)
    {
        if (string.IsNullOrEmpty(storageKey)) return;
        _cache.Remove(storageKey);
        _ = Task.Run(async () =>
        {
            try
            {
                var (folder, id) = Split(storageKey);
                await storage.DeleteAsync(folder, id, CancellationToken.None);
            }
            catch (StorageException ex) when (ex.Code == ErrorCodes.FileNotFound) { }   // already gone
            catch (Exception ex)
            {
                logger.LogWarning("A replaced photo stays in storage (remove it by hand): {Problem}", ex.Message);
            }
        });
    }

    /// <summary>
    /// Records a just-stored photo through the caller's database call: refused (or the database failed) = the new photo is
    /// removed again; done = the photo it replaced (data.oldStorageKey) is removed.
    /// </summary>
    public Task<SqlResult<JsonElement>> RecordAsync(PhotoFile? photo, Func<Task<SqlResult<JsonElement>>> save) =>
        RecordAsync([photo?.StorageKey], save);   // [20-12-2026] one place for both

    /// <summary>[20-12-2026] The same for several new files at once (a student's photo and mark sheet); also data.oldStorageKeys.</summary>
    public async Task<SqlResult<JsonElement>> RecordAsync(string?[] newKeys, Func<Task<SqlResult<JsonElement>>> save)
    {
        SqlResult<JsonElement> result;
        try { result = await save(); }
        catch { RemoveAll(newKeys); throw; }

        if (!result.IsSuccess) RemoveAll(newKeys);
        else if (result.Data.ValueKind == JsonValueKind.Object)
        {
            if (result.Data.TryGetProperty("oldStorageKey", out var old)) RemoveLater(old.GetString());
            if (result.Data.TryGetProperty("oldStorageKeys", out var olds) && olds.ValueKind == JsonValueKind.Array)
                foreach (var key in olds.EnumerateArray()) RemoveLater(key.GetString());
        }
        return result;
    }

    /// <summary>[20-12-2026] Removes files just stored when what used them failed (e.g. the photo when the PDF upload failed).</summary>
    public void RemoveAll(IEnumerable<string?> keys)
    {
        foreach (var key in keys) RemoveLater(key);
    }

    public void Dispose() => _cache.Dispose();

    private void Count(string folder, int actor, int perDay)   // [20-12-2026] per folder, with its own number
    {
        var today = counts.GetOrCreate($"files:{folder}:{actor}", e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromDays(1);
            e.Size = 1;
            return new StrongBox<int>();
        })!;
        if (Interlocked.Increment(ref today.Value) > perDay)
            throw new StorageException(ErrorCodes.PhotoLimit, $"One person saved more than {perDay} files in {folder} today.");
    }

    private void Keep(string key, byte[] bytes) =>
        _cache.Set(key, bytes, new MemoryCacheEntryOptions { Size = bytes.Length, SlidingExpiration = KeepUnused });

    private static (string Folder, string Id) Split(string key)
    {
        var cut = key.LastIndexOf('/') + 1;
        return (key[..cut], key[cut..]);
    }

    /// <summary>Never more than a photo may be: a bigger answer is not ours.</summary>
    private static async Task<byte[]> ReadAsync(Stream content, int max, CancellationToken ct)   // [24-12-2026] + max (documents)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        for (int read; (read = await content.ReadAsync(chunk, ct)) > 0;)
        {
            if (buffer.Length + read > max) throw new StorageException(ErrorCodes.FileNotFound, "A stored file is larger than it can be.");
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }
}
