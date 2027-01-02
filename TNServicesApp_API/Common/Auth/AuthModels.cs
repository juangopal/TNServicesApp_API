using System.ComponentModel.DataAnnotations;

namespace TNServicesApp_API.Common.Auth;

public sealed class LoginRequest
{
    /// <summary>
    /// The person's e-mail (dbo.Users.Email). [16-12-2026] Plain letters only: SQL Server treats look-alike letters as
    /// equal ("ａ" = "a"), so each spelling would have got its own five password tries for the same account.
    /// </summary>
    [Required(ErrorMessage = "Enter your e-mail address.")]
    [RegularExpression(EmailRule.Pattern, ErrorMessage = "Enter a valid e-mail address.")]
    [StringLength(80, ErrorMessage = "This e-mail address is too long.")]
    public string Username { get; set; } = string.Empty;

    [Required(ErrorMessage = "Enter your password."), StringLength(128, ErrorMessage = "This password is too long.")]
    public string Password { get; set; } = string.Empty;

    [Required(ErrorMessage = "Choose a service."), RegularExpression("^[a-z]{2,30}$", ErrorMessage = "Choose a service.")]
    public string Domain { get; set; } = string.Empty;
}

/// <summary>[17-12-2026] The 6-digit code from the mail (sign-in of a top role, or forgot password).</summary>
public sealed class CodeRequest
{
    [Required(ErrorMessage = "Enter the 6-digit code from the e-mail.")]
    [RegularExpression("^[0-9]{6}$", ErrorMessage = "Enter the 6-digit code from the e-mail.")]
    public string Code { get; set; } = string.Empty;
}

/// <summary>
/// [17-12-2026] A new own password (first sign-in or forgot password). Rule: 8 to 128 characters with at least one letter
/// and one number. The front end shows the same rule (LoginPage.tsx).
/// </summary>
public sealed class NewPasswordRequest
{
    [Required(ErrorMessage = "Enter a new password.")]
    [StringLength(128, MinimumLength = 8, ErrorMessage = "Use at least 8 characters.")]
    [RegularExpression("^(?=.*[A-Za-z])(?=.*[0-9]).+$", ErrorMessage = "Use at least one letter and one number.")]
    public string Password { get; set; } = string.Empty;
}

/// <summary>
/// [20-12-2026] Profile: change my own password. The current one proves it is really the person (a browser left open is
/// not enough); the new one follows the same rule as <see cref="NewPasswordRequest"/>.
/// </summary>
public sealed class ChangePasswordRequest
{
    [Required(ErrorMessage = "Enter your current password.")]
    [StringLength(128, ErrorMessage = "This password is too long.")]
    public string CurrentPassword { get; set; } = string.Empty;

    [Required(ErrorMessage = "Enter a new password.")]
    [StringLength(128, MinimumLength = 8, ErrorMessage = "Use at least 8 characters.")]
    [RegularExpression("^(?=.*[A-Za-z])(?=.*[0-9]).+$", ErrorMessage = "Use at least one letter and one number.")]
    public string Password { get; set; } = string.Empty;
}

/// <summary>[17-12-2026] Forgot password: the e-mail and the service it belongs to.</summary>
public sealed class ForgotRequest
{
    [Required(ErrorMessage = "Enter your e-mail address.")]
    [RegularExpression(EmailRule.Pattern, ErrorMessage = "Enter a valid e-mail address.")]
    [StringLength(80, ErrorMessage = "This e-mail address is too long.")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Choose a service."), RegularExpression("^[a-z]{2,30}$", ErrorMessage = "Choose a service.")]
    public string Domain { get; set; } = string.Empty;
}

internal static class EmailRule
{
    public const string Pattern = "^[!-?A-~]+@[!-?A-~]+$";   // [17-12-2026] one place for both forms
}

/// <summary>What the browser learns about the signed-in user (no secrets).</summary>
/// <param name="Theme">null = not stored on the server; the browser keeps its own choice.
/// [02-01-2027] change 058: always null here. The theme is kept with the account (dbo.UserPreferences) and comes with the
/// domain's profile (GET /api/{domain}/me); the browser keeps nothing.
/// [02-01-2027] (owner: faster theme) filled again, from the account, in the page-load (GET /api/auth/session) and signed-in
/// answers (ISessionThemeSource, AuthController.WithThemeAsync); still null in "stay signed in" (refresh) answers.</param>
public sealed record SessionInfo(
    string Name,
    string Email,
    string Role,
    string Domain,
    DateTime ExpiresAt,
    int WarningBeforeExpirySeconds,
    string? Theme);

/// <summary>
/// [17-12-2026] The answer of every sign-in step: what the screen shows next.
///   done     - signed in (<see cref="Session"/>)
///   code     - enter the 6-digit code sent to <see cref="SentTo"/> (works <see cref="Minutes"/> minutes)
///   password - set an own password (<see cref="Purpose"/>: "sign-in" = first sign-in, "reset" = forgot password)
///   signin   - the new password is saved: sign in with it
/// The step itself (which person, which code) is kept in an encrypted HttpOnly cookie, never in the page.
/// </summary>
/// [20-12-2026] <see cref="TabKey"/>: made when a sign-in starts (login, forgot password) and sent in EVERY step answer, only to
/// the tab that asked; the tab keeps it in its sessionStorage and shows it with the next step and, once signed in, on every
/// request (TabKey.cs). It also names the tab's own cookies, so several people can be signed in in one browser.
public sealed record SignInStep(string Next, SessionInfo? Session = null, int? Minutes = null, string? SentTo = null,
                                string? Purpose = null, string? TabKey = null);

public static class SignInNext
{
    public const string Done = "done";
    public const string Code = "code";
    public const string Password = "password";
    public const string SignIn = "signin";
}
