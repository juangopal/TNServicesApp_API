using System.ComponentModel.DataAnnotations;

namespace TNServicesApp_API.Common.Auth;

public sealed class LoginRequest
{
    /// <summary>The staff member's e-mail (Staff_Profile.Email).</summary>
    [Required, EmailAddress(ErrorMessage = "Enter a valid e-mail address."), StringLength(80)]
    public string Username { get; set; } = string.Empty;

    [Required, StringLength(128, MinimumLength = 1)]
    public string Password { get; set; } = string.Empty;

    [Required, RegularExpression("^[a-z]{2,30}$", ErrorMessage = "Invalid service.")]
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
