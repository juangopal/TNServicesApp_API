using System.ComponentModel.DataAnnotations;

namespace TNServicesApp_API.Common.Configuration;

/// <summary>JWT signing + lifetime. Key MUST come from User Secrets / env var outside Development.</summary>
public sealed class JwtOptions
{
    public const string Section = "Jwt";
    [Required] public string Issuer { get; set; } = "TNServicesApp";
    [Required] public string Audience { get; set; } = "TNServicesApp.Web";
    [Required, MinLength(32)] public string Key { get; set; } = string.Empty;
    [Range(0.5, 1440)] public double ExpiryMinutes { get; set; } = 30;
    [Range(0.1, 60)] public double WarningBeforeExpiryMinutes { get; set; } = 2;
}

/// <summary>Brute-force protection for sign-in.</summary>
public sealed class AuthOptions
{
    public const string Section = "Auth";
    [Range(3, 20)] public int MaxFailedAttempts { get; set; } = 5;
    [Range(1, 1440)] public int LockoutMinutes { get; set; } = 15;
    /// <summary>How long a positive "session is active" answer is cached in memory.</summary>
    [Range(0, 60)] public int SessionCacheSeconds { get; set; } = 10;
}

public sealed class RateLimitOptions
{
    public const string Section = "RateLimiting";
    [Range(10, 10000)] public int PermitPerMinute { get; set; } = 300;
    [Range(1, 100)] public int LoginPermitPerMinute { get; set; } = 10;
    [Range(1, 200)] public int UploadPermitPerMinute { get; set; } = 20;
}

public sealed class BrevoOptions
{
    public const string Section = "Brevo";
    /// <summary>Set with: dotnet user-secrets set "Brevo:ApiKey" "xkeysib-..."</summary>
    public string ApiKey { get; set; } = string.Empty;
    public string BaseUrl { get; set; } = "https://api.brevo.com/v3/";
    [EmailAddress] public string SenderEmail { get; set; } = "noreply@example.com";
    public string SenderName { get; set; } = "TN Services";

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ApiKey) && !ApiKey.StartsWith("REPLACE", StringComparison.OrdinalIgnoreCase);
}

public sealed class EmailOptions
{
    public const string Section = "Email";
    [Range(1, 100000)] public int DailyLimit { get; set; } = 300;          // Brevo free tier
    [Range(1, 100)] public int BatchSize { get; set; } = 10;
    [Range(5, 3600)] public int PollSeconds { get; set; } = 30;
    [Range(1, 20)] public int MaxAttempts { get; set; } = 5;
    [Range(5, 3600)] public int RetryBaseDelaySeconds { get; set; } = 60;
}

/// <summary>Zoho WorkDrive (India DC by default). Secrets via User Secrets.</summary>
public sealed class ZohoWorkDriveOptions
{
    public const string Section = "ZohoWorkDrive";
    public string ClientId { get; set; } = string.Empty;
    public string ClientSecret { get; set; } = string.Empty;
    public string RefreshToken { get; set; } = string.Empty;
    /// <summary>WorkDrive folder (resource id) where uploads are stored.</summary>
    public string ParentFolderId { get; set; } = string.Empty;
    public string AccountsUrl { get; set; } = "https://accounts.zoho.in";
    public string ApiBaseUrl { get; set; } = "https://www.zohoapis.in/workdrive/api/v1";
    /// <summary>{0} = resource id</summary>
    public string DownloadUrlTemplate { get; set; } = "https://download.zoho.in/v1/workdrive/download/{0}";

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ClientId) && !ClientId.StartsWith("REPLACE", StringComparison.OrdinalIgnoreCase) &&
        !string.IsNullOrWhiteSpace(ClientSecret) && !string.IsNullOrWhiteSpace(RefreshToken) &&
        !string.IsNullOrWhiteSpace(ParentFolderId);
}

/// <summary>
/// One entry per business domain. Each domain has its OWN database (no shared DB);
/// <see cref="ConnectionStringName"/> points at ConnectionStrings:&lt;name&gt;.
/// </summary>
public sealed class DomainDefinition
{
    public const string Section = "Domains";
    [Required, RegularExpression("^[a-z]{2,30}$")] public string Code { get; set; } = string.Empty;
    [Required] public string Name { get; set; } = string.Empty;
    public bool Enabled { get; set; }
    public int SortOrder { get; set; }
    public string ConnectionStringName { get; set; } = string.Empty;
}
