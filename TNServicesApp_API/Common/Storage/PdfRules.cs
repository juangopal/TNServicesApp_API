using System.Text;
using TNServicesApp_API.Common.Http;

namespace TNServicesApp_API.Common.Storage;

/// <summary>
/// [20-12-2026] New. A document people upload as a PDF (a student's mark sheet, change 021). What the browser says is not
/// trusted: the bytes must start like a PDF, end like one, and be at most 2 MB. A PDF can also carry things that run or open
/// by themselves (scripts, launching programs, files packed inside, forms that send data away); every PDF name is read
/// (with its #xx spellings decoded, so "/Java#53cript" counts too) and a file with any of them is refused.
/// Parts packed inside compressed streams can't be read without a PDF library; browsers show PDFs in their own safe viewer,
/// and the file is always sent back as a PDF that the browser may not guess another type for (EducationFilesController).
/// Keep the numbers in step with the app: MARK_SHEET in src/domains/education/api/registryApi.ts.
/// </summary>
public static class PdfRules
{
    public const int MaxBytes = 2 * 1024 * 1024;
    public const long MaxRequestBytes = PhotoRules.MaxRequestBytes + MaxBytes + 64 * 1024;   // photo + PDF + the form fields
    public const string ContentType = "application/pdf";
    private const int MinBytes = 64, EndWindow = 1024;

    private static readonly HashSet<string> Active = new(StringComparer.Ordinal)
    {
        "JavaScript", "JS", "Launch", "EmbeddedFile", "EmbeddedFiles", "RichMedia", "XFA", "SubmitForm", "ImportData", "GoToE",
    };

    /// <summary>[24-12-2026] What a PDF is: Safe; Locked (a password, e.g. an e-Aadhaar download: nobody could open it in the
    /// app's viewer, so it is refused with its own plain message); or Invalid.</summary>
    internal enum PdfState { Safe, Locked, Invalid }

    /// <summary>The file's bytes, or MARKSHEET_INVALID; [24-12-2026] MARKSHEET_LOCKED for a PDF with a password.
    /// [02-01-2027] change 059: + the codes to refuse with (the approval letter has its own words).</summary>
    public static byte[] Check(IFormFile? file, string invalidCode = ErrorCodes.MarkSheetInvalid, string lockedCode = ErrorCodes.MarkSheetLocked)
    {
        if (file is null || file.Length < MinBytes || file.Length > MaxBytes) throw Invalid(invalidCode);
        var bytes = new byte[file.Length];
        using (var stream = file.OpenReadStream()) stream.ReadExactly(bytes);
        return Inspect(bytes) switch
        {
            PdfState.Safe => bytes,
            PdfState.Locked => throw new StorageException(lockedCode, "PDF refused: it has a password."),   // [02-01-2027] + lockedCode
            _ => throw Invalid(invalidCode),
        };
    }

    /// <summary>[24-12-2026] was IsSafe (true / false): now also tells a locked PDF apart (ProofRules uses it too).</summary>
    internal static PdfState Inspect(ReadOnlySpan<byte> pdf) =>
        !pdf.StartsWith("%PDF-"u8) || pdf[^Math.Min(EndWindow, pdf.Length)..].IndexOf("%%EOF"u8) < 0 ? PdfState.Invalid : Names(pdf);

    /// <summary>One pass over the file: each "/Name" is read up to the next delimiter, its #xx escapes decoded.
    /// [24-12-2026] An active name -> Invalid at once; /Encrypt (the file has a password) -> Locked, unless an active name follows.</summary>
    private static PdfState Names(ReadOnlySpan<byte> pdf)
    {
        var locked = false;
        Span<byte> name = stackalloc byte[32];   // longer names are none of ours
        for (var at = pdf.IndexOf((byte)'/'); at >= 0 && at < pdf.Length;)
        {
            var length = 0;
            var i = at + 1;
            for (; i < pdf.Length && !IsDelimiter(pdf[i]); i++)
            {
                var b = pdf[i];
                if (b == '#' && i + 2 < pdf.Length && IsHex(pdf[i + 1]) && IsHex(pdf[i + 2]))
                {
                    b = (byte)(Hex(pdf[i + 1]) << 4 | Hex(pdf[i + 2]));
                    i += 2;
                }
                if (length < name.Length) name[length] = b;
                length++;
            }
            if (length <= name.Length)
            {
                var found = Encoding.ASCII.GetString(name[..length]);
                if (Active.Contains(found)) return PdfState.Invalid;
                locked |= found == "Encrypt";   // [24-12-2026]
            }
            var next = pdf[i..].IndexOf((byte)'/');
            at = next < 0 ? -1 : i + next;
        }
        return locked ? PdfState.Locked : PdfState.Safe;   // [24-12-2026] was: return false (no active name)
    }

    private static bool IsDelimiter(byte b) => b is (byte)'/' or (byte)'(' or (byte)')' or (byte)'<' or (byte)'>' or (byte)'['
        or (byte)']' or (byte)'{' or (byte)'}' or (byte)'%' or (byte)' ' or (byte)'\r' or (byte)'\n' or (byte)'\t' or (byte)'\f' or 0;

    private static bool IsHex(byte b) => b is >= (byte)'0' and <= (byte)'9' or >= (byte)'a' and <= (byte)'f' or >= (byte)'A' and <= (byte)'F';

    private static int Hex(byte b) => b <= '9' ? b - '0' : (b | 0x20) - 'a' + 10;

    private static StorageException Invalid(string code) => new(code, "PDF refused: not a plain PDF of at most 2 MB.");   // [02-01-2027] + code
}
