using System.Buffers.Text;
using System.Text;
using System.Text.RegularExpressions;

namespace TNServicesApp_API.Common.Storage;

/// <summary>
/// [16-12-2026] One stored file. Its id is "{time-ordered guid}.{file name in base64url}", so every file has its own unique
/// place, and name and upload time need no database table. The id can be shown: it only works together with the folder,
/// which the server decides.
/// </summary>
public sealed partial record StoredFile(string Id, string Name, long Size, DateTime UploadedAt)
{
    private const int GuidLength = 32;

    [GeneratedRegex("^[0-9a-f]{32}\\.[A-Za-z0-9_-]{2,160}\\z")]
    private static partial Regex IdFormat();

    public bool IsPicture => FileRules.ContentTypeOf(Name).StartsWith("image/", StringComparison.Ordinal);

    public static StoredFile New(string name, long size) =>
        FromId($"{Guid.CreateVersion7():N}.{Base64Url.EncodeToString(Encoding.UTF8.GetBytes(name))}", size)!;

    /// <summary>null when it isn't an id of ours, so a made-up one ("../other/file") never reaches Zoho.</summary>
    public static StoredFile? FromId(string id, long size = 0)
    {
        if (!IdFormat().IsMatch(id) || !Base64Url.IsValid(id.AsSpan(GuidLength + 1))) return null;
        var name = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(id.AsSpan(GuidLength + 1)));
        var milliseconds = Convert.ToInt64(id[..12], 16);   // a version 7 guid starts with its time
        return milliseconds > DateTimeOffset.MaxValue.ToUnixTimeMilliseconds() ? null
            : new(id, name, size, DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).UtcDateTime);
    }
}
