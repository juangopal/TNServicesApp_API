using System.Buffers;
using TNServicesApp_API.Common.Http;

namespace TNServicesApp_API.Common.Storage;

/// <summary>
/// [20-12-2026] New. A person's photo (change 019). The app crops it and draws it twice as a JPEG: 512 x 512 (kept in
/// Zoho Stratus) and 128 x 128 (kept in the database, so lists show faces without asking Zoho). What the browser says is
/// not trusted: each part must really be a plain JPEG of exactly that size, and everything that isn't the picture itself
/// (camera details, GPS place, comments, extra data hidden after the end) is removed before anything is stored.
/// Keep the numbers in step with the app: src/shared/files/photo.ts.
/// </summary>
public static class PhotoRules
{
    public const int Size = 512, SmallSize = 128;
    public const int MaxBytes = 512 * 1024, MaxSmallBytes = 8000;   // 8000 = the database column (Files.Thumbnail)
    public const long MaxRequestBytes = MaxBytes + MaxSmallBytes + 64 * 1024;   // both parts and the form fields around them
    public const string ContentType = "image/jpeg";

    /// <summary>The cleaned picture, or PHOTO_INVALID.</summary>
    public static byte[] Clean(IFormFile? file, int size, int maxBytes)
    {
        if (file is null || file.Length < 4 || file.Length > maxBytes) throw Invalid();
        var bytes = new byte[file.Length];
        using (var stream = file.OpenReadStream()) stream.ReadExactly(bytes);
        return Clean(bytes, size) ?? throw Invalid();
    }

    /// <summary>
    /// Walks the JPEG part by part. Kept: the tables and the picture (DQT, DHT, DRI, SOF0 = a plain "baseline" JPEG, SOS
    /// and its data, EOI). Dropped: APP0-APP15 (camera details, GPS, profiles, preview pictures) and COM (comments).
    /// Any other part, another size, or a picture in more than one pass = null. Bytes after the end are cut off.
    /// </summary>
    internal static byte[]? Clean(ReadOnlySpan<byte> jpg, int size)
    {
        if (jpg.Length < 4 || jpg[0] != 0xFF || jpg[1] != 0xD8) return null;
        var output = new ArrayBufferWriter<byte>(jpg.Length);
        output.Write<byte>([0xFF, 0xD8]);
        var sawFrame = false;

        for (var at = 2; at + 4 <= jpg.Length;)
        {
            if (jpg[at] != 0xFF) return null;
            var marker = jpg[at + 1];
            if (marker == 0xFF) { at++; continue; }   // a fill byte before the next part
            var length = (jpg[at + 2] << 8) | jpg[at + 3];   // counts its own 2 bytes
            if (length < 2 || at + 2 + length > jpg.Length) return null;
            var part = jpg.Slice(at, 2 + length);

            switch (marker)
            {
                case >= 0xE0 and <= 0xEF or 0xFE:   // APPn, COM: never stored
                    break;
                case 0xDB or 0xC4 or 0xDD:          // DQT, DHT, DRI
                    output.Write(part);
                    break;
                case 0xC0:                          // SOF0: 8-bit, size x size, grey (1) or colour (3)
                    var parts = part.Length > 9 ? part[9] : 0;
                    if (sawFrame || part[4] != 8 || ((part[5] << 8) | part[6]) != size || ((part[7] << 8) | part[8]) != size
                        || parts is not (1 or 3) || length != 8 + 3 * parts) return null;
                    sawFrame = true;
                    output.Write(part);
                    break;
                case 0xDA:                          // SOS: the picture data follows, up to EOI
                    var end = sawFrame ? PictureEnd(jpg, at + 2 + length) : -1;
                    if (end < 0) return null;
                    output.Write(jpg[at..(end + 2)]);
                    return output.WrittenSpan.ToArray();
                default:
                    return null;
            }
            at += 2 + length;
        }
        return null;
    }

    /// <summary>
    /// Where EOI (FF D9) starts. Inside the picture data FF is always followed by 00 (a real FF byte) or D0-D7 (restart
    /// points); any other mark means a second pass, which the app's JPEGs never have.
    /// </summary>
    private static int PictureEnd(ReadOnlySpan<byte> jpg, int from)
    {
        for (var i = from; i + 1 < jpg.Length; i++)
        {
            if (jpg[i] != 0xFF) continue;
            var next = jpg[i + 1];
            if (next == 0xD9) return i;
            if (next is 0x00 or (>= 0xD0 and <= 0xD7)) { i++; continue; }
            return -1;
        }
        return -1;
    }

    private static StorageException Invalid() => new(ErrorCodes.PhotoInvalid, "Photo refused: not a plain JPEG of the expected size.");
}
