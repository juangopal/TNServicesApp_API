using System.ComponentModel.DataAnnotations;

namespace TNServicesApp_API.Common.Auth;

public sealed class LoginRequest
{
    /// <summary>
    /// The staff member's e-mail (Staff_Profile.Email). [16-12-2026] Plain letters only: SQL Server treats look-alike letters as
    /// equal ("ａ" = "a"), so each spelling would have got its own five password tries for the same account.
    /// </summary>
    [Required(ErrorMessage = "Enter your e-mail address.")]
    [RegularExpression("^[!-?A-~]+@[!-?A-~]+$", ErrorMessage = "Enter a valid e-mail address.")]
    [StringLength(80, ErrorMessage = "This e-mail address is too long.")]
    public string Username { get; set; } = string.Empty;

    [Required(ErrorMessage = "Enter your password."), StringLength(128, ErrorMessage = "This password is too long.")]
    public string Password { get; set; } = string.Empty;

    [Required(ErrorMessage = "Choose a service."), RegularExpression("^[a-z]{2,30}$", ErrorMessage = "Choose a service.")]
    public string Domain { get; set; } = string.Empty;
}

/// <summary>What the browser learns about the signed-in user (no secrets).</summary>
/// <param name="Theme">null = not stored on the server; the browser keeps its own choice.</param>
public sealed record SessionInfo(
    string Name,
    string Email,
    string Role,
    string Domain,
    DateTime ExpiresAt,
    int WarningBeforeExpirySeconds,
    string? Theme);
