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
    [Required, EmailAddress] public string SenderEmail { get; set; } = string.Empty;   // must be a verified sender in Brevo
    public string SenderName { get; set; } = "TN Services";
    /// <summary>
    /// [16-12-2026] Development only, kept in User Secrets. [17-12-2026] Every mail goes to the person AND a hidden copy (Bcc) to
    /// this inbox (was: to this inbox instead of the person), so the owner can follow several accounts' sign-ins.
    /// </summary>
    [EmailAddress] public string? TestRecipient { get; set; }

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ApiKey) && !ApiKey.StartsWith("REPLACE", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// [17-12-2026] Key for data the database must keep unreadable (mails waiting in the outbox; later Aadhaar numbers).
/// 32 random bytes in base64, kept in User Secrets / the server's environment, never in a file of the project:
///   dotnet user-secrets set "Crypto:DataKey" "&lt;base64 of 32 random bytes&gt;"
/// Changing it makes waiting mails unreadable (they are then marked failed), so it is set once per server.
/// </summary>
public sealed class CryptoOptions
{
    public const string Section = "Crypto";
    public string DataKey { get; set; } = string.Empty;

    public bool IsValid
    {
        get
        {
            Span<byte> key = stackalloc byte[32];
            return Convert.TryFromBase64String(DataKey, key, out var length) && length == 32;
        }
    }
}

public sealed class EmailOptions
{
    public const string Section = "Email";
    [Range(1, 100000)] public int DailyLimit { get; set; } = 300;          // Brevo free tier
    [Range(1, 20)] public int MaxAttempts { get; set; } = 5;
    [Range(5, 3600)] public int RetryBaseDelaySeconds { get; set; } = 60;
}

/// <summary>[16-12-2026] File storage: Zoho Catalyst Stratus, India. The three key values come from Docs/Set-StratusKey.ps1 (User Secrets).</summary>
public sealed class StratusOptions
{
    public const string Section = "Stratus";
    private const string DevelopmentEnding = "-development";

    public string ClientId { get; set; } = string.Empty;
    public string ClientSecret { get; set; } = string.Empty;
    public string RefreshToken { get; set; } = string.Empty;
    /// <summary>As shown in the Zoho console. The test bucket's name ends in "-development", the live one's doesn't.</summary>
    public string BucketUrl { get; set; } = string.Empty;
    public string ProjectId { get; set; } = string.Empty;
    public string AccountsUrl { get; set; } = "https://accounts.zoho.in";
    public string ApiUrl { get; set; } = "https://api.catalyst.zoho.in";

    // Our own limits, a little below Zoho's free ones (1,000 uploads, 10,000 downloads a month, 5 GB). Raise them with a paid plan.
    [Range(0, int.MaxValue)] public int UploadLimit { get; set; } = 950;
    [Range(0, int.MaxValue)] public int DownloadLimit { get; set; } = 9_500;
    [Range(0, int.MaxValue)] public int StoredMbLimit { get; set; } = 4_900;
    /// <summary>Where the usage is remembered. Empty = C:\ProgramData\TNServicesApp.</summary>
    public string UsageFile { get; set; } = string.Empty;

    public long StoredBytesLimit => StoredMbLimit * 1024L * 1024L;
    public string BucketHost => Uri.TryCreate(BucketUrl, UriKind.Absolute, out var url) ? url.Host : string.Empty;
    public bool IsDevelopmentBucket => BucketHost.Split('.')[0].EndsWith(DevelopmentEnding, StringComparison.Ordinal);
    public string BucketName => IsDevelopmentBucket ? BucketHost.Split('.')[0][..^DevelopmentEnding.Length] : BucketHost.Split('.')[0];

    public bool IsConfigured => BucketHost.Length > 0 &&
        Array.TrueForAll([ClientId, ClientSecret, RefreshToken, ProjectId], v => v.Length > 0 && !v.StartsWith("REPLACE", StringComparison.OrdinalIgnoreCase));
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
