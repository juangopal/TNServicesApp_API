using System.ComponentModel.DataAnnotations;

namespace TNServicesApp_API.Common.Security;

/// <summary>
/// [22-12-2026] New (change 023). The Aadhaar number (owner: "aadhar card number ... as mandatory one" for staff and
/// students). 12 digits, never starting with 0 or 1, and its last digit is a check digit (Verhoeff, as UIDAI builds it), so
/// a mistyped or made-up number is refused before it is saved. Spaces are allowed while typing ("1234 5678 9012").
/// How it is kept: <see cref="DataCrypto.Aadhaar"/>. The same check runs in the browser (src/shared/lib/aadhaar.ts).
/// </summary>
public static class Aadhaar
{
    private static readonly byte[,] Multiply =
    {
        { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 }, { 1, 2, 3, 4, 0, 6, 7, 8, 9, 5 }, { 2, 3, 4, 0, 1, 7, 8, 9, 5, 6 },
        { 3, 4, 0, 1, 2, 8, 9, 5, 6, 7 }, { 4, 0, 1, 2, 3, 9, 5, 6, 7, 8 }, { 5, 9, 8, 7, 6, 0, 4, 3, 2, 1 },
        { 6, 5, 9, 8, 7, 1, 0, 4, 3, 2 }, { 7, 6, 5, 9, 8, 2, 1, 0, 4, 3 }, { 8, 7, 6, 5, 9, 3, 2, 1, 0, 4 },
        { 9, 8, 7, 6, 5, 4, 3, 2, 1, 0 },
    };
    private static readonly byte[,] Permute =
    {
        { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 }, { 1, 5, 7, 6, 2, 8, 3, 0, 9, 4 }, { 5, 8, 0, 3, 7, 9, 6, 1, 4, 2 },
        { 8, 9, 1, 6, 0, 4, 3, 5, 2, 7 }, { 9, 4, 5, 3, 1, 2, 6, 8, 7, 0 }, { 4, 2, 8, 6, 5, 7, 3, 9, 0, 1 },
        { 2, 7, 9, 3, 8, 0, 6, 4, 1, 5 }, { 7, 0, 4, 6, 9, 1, 3, 2, 5, 8 },
    };

    /// <summary>The 12 digits without spaces, or null when it isn't a valid Aadhaar number.</summary>
    public static string? Clean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var digits = text.Replace(" ", "");
        if (digits.Length != 12 || digits[0] < '2' || !digits.All(char.IsAsciiDigit)) return null;
        var check = 0;
        for (var i = 0; i < 12; i++) check = Multiply[check, Permute[i % 8, digits[11 - i] - '0']];
        return check == 0 ? digits : null;
    }
}

/// <summary>[22-12-2026] Model check: empty is fine here (whether one is needed is decided by the procedure: AADHAAR_REQUIRED).</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class AadhaarAttribute() : ValidationAttribute("Please check the Aadhaar number: 12 digits, as printed on the card.")
{
    public override bool IsValid(object? value) => value is not string s || string.IsNullOrWhiteSpace(s) || Aadhaar.Clean(s) is not null;
}
