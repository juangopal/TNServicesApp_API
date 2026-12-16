using System.Globalization;
using System.IO.Compression;
using System.Text;
using TNServicesApp_API.Common.Http;

namespace TNServicesApp_API.Common.Storage;

/// <summary>
/// [16-12-2026] Which files people may upload. The name alone proves nothing (virus.exe renamed to photo.jpg), so the
/// beginning of the file must match its type too. Not a virus scanner.
/// </summary>
public static class FileRules
{
    public const int MaxFileMb = 10;
    public const long MaxRequestBytes = (MaxFileMb + 1) * 1024 * 1024;   // the file plus the form around it
    private const int MaxNameBytes = 100;   // Zoho allows 255 characters for folder + id

    private sealed record FileType(string ContentType, byte[] Start, string? OfficePart = null);

    private static readonly byte[] Zip = [0x50, 0x4B, 0x03, 0x04];   // Word and Excel files are zip files inside

    // Keep in step with ACCEPT in the front end (shared/files/FileManager.tsx)
    private static readonly Dictionary<string, FileType> Allowed = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = new("application/pdf", "%PDF-"u8.ToArray()),
        [".jpg"] = new("image/jpeg", [0xFF, 0xD8, 0xFF]),
        [".jpeg"] = new("image/jpeg", [0xFF, 0xD8, 0xFF]),
        [".png"] = new("image/png", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]),
        [".docx"] = new("application/vnd.openxmlformats-officedocument.wordprocessingml.document", Zip, "word/document.xml"),
        [".xlsx"] = new("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", Zip, "xl/workbook.xml"),
    };

    /// <summary>Returns the cleaned name and the type WE decided on; what the browser claims is ignored.</summary>
    public static (string Name, string ContentType) Check(IFormFile file)
    {
        if (file.Length == 0) throw new StorageException(ErrorCodes.FileEmpty, "The file is empty.");
        if (file.Length > MaxFileMb * 1024L * 1024L) throw new StorageException(ErrorCodes.FileTooLarge, "The file is too large.");

        var name = CleanName(file.FileName);
        if (!Allowed.TryGetValue(Path.GetExtension(name), out var type) || !ContentMatches(file, type))
            throw new StorageException(ErrorCodes.FileTypeNotAllowed, "This file type is not allowed.");
        return (name, type.ContentType);
    }

    public static string ContentTypeOf(string name) =>
        Allowed.TryGetValue(Path.GetExtension(name), out var type) ? type.ContentType : "application/octet-stream";

    private static bool ContentMatches(IFormFile file, FileType type)
    {
        using var stream = file.OpenReadStream();
        Span<byte> start = stackalloc byte[type.Start.Length];
        if (stream.ReadAtLeast(start, start.Length, throwOnEndOfStream: false) < start.Length || !start.SequenceEqual(type.Start)) return false;
        if (type.OfficePart is null) return true;

        // Must really be Word/Excel, and without macros. Only the zip's table of contents is read; nothing is unpacked.
        try
        {
            stream.Position = 0;
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
            return zip.GetEntry(type.OfficePart) is not null
                && !zip.Entries.Any(e => e.Name.Equals("vbaProject.bin", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception) { return false; }   // a damaged zip can fail in many ways; none of them is a file we want
    }

    /// <summary>File name only, without folders or invisible characters (which can disguise "exe.pdf"), shortened when very long.</summary>
    private static string CleanName(string fileName)
    {
        var name = fileName[(fileName.LastIndexOfAny(['/', '\\']) + 1)..];
        name = string.Concat(name.EnumerateRunes().Where(r =>
            Rune.GetUnicodeCategory(r) is not (UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.PrivateUse))).Trim();

        var extension = Path.GetExtension(name);
        var title = Path.GetFileNameWithoutExtension(name).Trim();
        if (title.Length == 0) title = "file";
        if (title.Length > MaxNameBytes) title = title[..MaxNameBytes];   // first a quick cut: a 15,000-letter name took seconds below
        while (Encoding.UTF8.GetByteCount(title) + extension.Length > MaxNameBytes && title.Length > 1)
            title = title[..StringInfo.ParseCombiningCharacters(title)[^1]];   // whole letters only: never cut a Tamil letter in half
        return title + extension;
    }
}
