using TNServicesApp_API.Common.Http;

namespace TNServicesApp_API.Common.Storage;

/// <summary>
/// [24-12-2026] New (change 031). An identity proof people upload (a role member's Aadhaar card, owner: "for role members need
/// to upload aadhar proof along with number is mandatory"): a photo (JPEG, PNG, WebP) or a plain PDF of at most 2 MB. What the
/// browser says is not trusted: the type comes from the file's first bytes; a PDF must pass PdfRules (no scripts, launches,
/// packed files or forms). The file is kept as it is (a card must stay readable), but ENCRYPTED before storage
/// (PhotoStore.SaveSecretAsync) and only ever sent back to the people allowed to see it (TNS_SP_Files), never cached.
/// Keep the numbers in step with the app: AADHAAR_PROOF in src/domains/education/users/usersApi.ts.
/// </summary>
public static class ProofRules
{
    public const int MaxBytes = 2 * 1024 * 1024;
    public const long MaxRequestBytes = PdfRules.MaxRequestBytes;   // a photo + this file + the form fields (as photo + mark sheet)
    private const int MinBytes = 64;

    /// <summary>The file's bytes, its type and a plain name for it; AADHAAR_PROOF_INVALID otherwise.</summary>
    public static (byte[] Bytes, string ContentType, string FileName) Check(IFormFile? file)
    {
        if (file is null || file.Length < MinBytes || file.Length > MaxBytes) throw Invalid();
        var bytes = new byte[file.Length];
        using (var stream = file.OpenReadStream()) stream.ReadExactly(bytes);
        ReadOnlySpan<byte> b = bytes;
        if (b.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF])) return (bytes, "image/jpeg", "aadhaar-proof.jpg");
        if (b.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])) return (bytes, "image/png", "aadhaar-proof.png");
        if (b.StartsWith("RIFF"u8) && b[8..12].SequenceEqual("WEBP"u8)) return (bytes, "image/webp", "aadhaar-proof.webp");
        // [24-12-2026] a PDF with a password (every e-Aadhaar download has one) could never be opened in the app: its own message
        return PdfRules.Inspect(b) switch
        {
            PdfRules.PdfState.Safe => (bytes, PdfRules.ContentType, "aadhaar-proof.pdf"),
            PdfRules.PdfState.Locked => throw new StorageException(ErrorCodes.AadhaarProofLocked, "Aadhaar proof refused: the PDF has a password."),
            _ => throw Invalid(),
        };
    }

    private static StorageException Invalid() => new(ErrorCodes.AadhaarProofInvalid, "Aadhaar proof refused: not a photo or plain PDF of at most 2 MB.");
}
