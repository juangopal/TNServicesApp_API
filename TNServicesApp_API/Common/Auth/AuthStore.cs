using TNServicesApp_API.Common.Data;
using TNServicesApp_API.Common.Mail;

namespace TNServicesApp_API.Common.Auth;

/// <summary>[17-12-2026] One account as the sign-in steps need it (TNS_SP_Auth 'find' / 'find-by-id' / 'session-refresh').</summary>
public sealed record Account(
    int UserId,
    byte RoleId,
    string Role,
    string Name,
    string Email,
    string? PasswordHash,
    bool MustChangePassword,
    DateTimeOffset? TempPasswordExpiresAt,
    bool IsActive,
    string? InactiveReason,
    // [02-01-2027] change 068 (owner: "configure the session expiry minutes through settings page(dev only)"): minutes a new token lasts,
    // dbo.Settings SessionMinutes (Settings > Sign-in length); null (another domain, no row) = Jwt:ExpiryMinutes
    int? SessionMinutes = null);

/// <summary>[17-12-2026] The answer of the step procedures; each step fills only its own fields.</summary>
public sealed record StepAnswer(
    Guid? ChallengeId = null,
    int? Minutes = null,
    int? UserId = null,
    string? Purpose = null,
    int? TriesLeft = null,
    Guid[]? EndedSessionIds = null,
    int? MaxTries = null);   // [17-12-2026] code-create / code-resend / code-rules: wrong codes that lock a code

public sealed record SessionStart(int UserId, Guid SessionId, string TokenHash, DateTime ExpiresAt, string Device,
                                  string? UserAgent, string? IpAddress, Guid? ChallengeId);

public sealed record SessionRefresh(Guid SessionId, string TokenHash, Guid NewSessionId, string NewTokenHash, DateTime ExpiresAt,
                                    string? IpAddress);

public static class CodePurpose
{
    public const string SignIn = "sign-in";
    public const string Reset = "reset";
    public const string Ceremony = "ceremony";   // [24-12-2026] change 027: a change of a ceremony's rules (Developer, Super Admin)
    public const string FamilyEmail = "family-email";   // [25-12-2026] change 035: a family's e-mail, proven before it is saved (TNS_SP_Invitations)
    public const string StaffEmail = "staff-email";     // [25-12-2026] change 038: a ceremony staff member's e-mail, the same way (TNS_SP_SchoolStaff)
    public const string Settings = "settings";          // [27-12-2026] change 051: one maintenance step of the Settings page (Developer)
}

/// <summary>
/// [17-12-2026] New: replaces StaffAuthStore (it called dbo.TNS_006 / TNS_007, removed with change 011).
/// Every sign-in step runs through dbo.TNS_SP_Auth in the chosen domain's own database. The flows and answer codes
/// are described in EDUCATION_DB_NOTES.txt section 6.1. Only fingerprints of tokens and codes reach the database, never
/// the token or the code itself; mail bodies arrive encrypted (MailPacket).
/// A database that can't be reached throws DataAccessException (the global handler answers "try again").
/// </summary>
public sealed class AuthStore(IDataAccess db)
{
    // [02-01-2027] change 060: procedure names without numbers (was TNS_008_SP_Auth)
    private const string Sp = "dbo.TNS_SP_Auth";

    public Task<SqlResult<Account>> FindAsync(string domain, string email, CancellationToken ct) =>
        db.ExecuteAsync<Account>(domain, Sp, "find", new { email }, ct);

    /// <param name="withHash">true only when the password itself must be checked.</param>
    public Task<SqlResult<Account>> FindByIdAsync(string domain, int userId, bool withHash, CancellationToken ct) =>
        db.ExecuteAsync<Account>(domain, Sp, "find-by-id", new { userId, withHash }, ct);

    public Task<SqlResult<StepAnswer>> StartSessionAsync(string domain, SessionStart s, CancellationToken ct) =>
        db.ExecuteAsync<StepAnswer>(domain, Sp, "session-start", s, ct);

    /// <summary>OK, or why not: SESSION_INVALID / REPLACED / ENDED / REVOKED / EXPIRED. One index read.</summary>
    public Task<SqlResult<StepAnswer>> SessionActiveAsync(string domain, Guid sessionId, CancellationToken ct) =>
        db.ExecuteAsync<StepAnswer>(domain, Sp, "session-active", new { sessionId }, ct);

    public Task<SqlResult<Account>> RefreshSessionAsync(string domain, SessionRefresh s, CancellationToken ct) =>
        db.ExecuteAsync<Account>(domain, Sp, "session-refresh", s, ct);

    /// <summary>Sign-out. Repeating it is fine.</summary>
    public Task<SqlResult<StepAnswer>> EndSessionAsync(string domain, Guid sessionId, CancellationToken ct) =>
        db.ExecuteAsync<StepAnswer>(domain, Sp, "session-end", new { sessionId }, ct);

    /// <param name="codeHash">null = a step without a code (first own password of a Coordinator or Staff).</param>
    public Task<SqlResult<StepAnswer>> CreateCodeAsync(string domain, int userId, string purpose, Guid challengeId, string? codeHash,
                                                       MailPacket? mail, string? ipAddress, CancellationToken ct) =>
        db.ExecuteAsync<StepAnswer>(domain, Sp, "code-create", new { userId, purpose, challengeId, codeHash, mail, ipAddress }, ct);

    /// <summary>[24-12-2026] Change 027: a code for ONE change of a ceremony's rules; intent = "eventId:option:invitations"
    /// (TNS_SP_Lists event-rules accepts the code only for exactly that change). Developer / Super Admin only (TNS_SP_Auth checks).</summary>
    public Task<SqlResult<StepAnswer>> CreateCeremonyCodeAsync(string domain, int userId, Guid challengeId, string codeHash, MailPacket mail,
                                                               string intent, string? ipAddress, CancellationToken ct) =>
        db.ExecuteAsync<StepAnswer>(domain, Sp, "code-create", new { userId, purpose = CodePurpose.Ceremony, challengeId, codeHash, mail, intent, ipAddress }, ct);

    /// <summary>[27-12-2026] Change 051: a code for ONE maintenance step of the Settings page; intent = the step ("signins-clear":
    /// TNS_SP_Lists signins-clear accepts the code only for it). The Developer only, never resent (TNS_SP_Auth checks).</summary>
    public Task<SqlResult<StepAnswer>> CreateSettingsCodeAsync(string domain, int userId, Guid challengeId, string codeHash, MailPacket mail,
                                                               string intent, string? ipAddress, CancellationToken ct) =>
        db.ExecuteAsync<StepAnswer>(domain, Sp, "code-create", new { userId, purpose = CodePurpose.Settings, challengeId, codeHash, mail, intent, ipAddress }, ct);

    public Task<SqlResult<StepAnswer>> ResendCodeAsync(string domain, Guid challengeId, Guid newChallengeId, string codeHash,
                                                       MailPacket mail, CancellationToken ct) =>
        db.ExecuteAsync<StepAnswer>(domain, Sp, "code-resend", new { challengeId, newChallengeId, codeHash, mail }, ct);

    /// <summary>
    /// [17-12-2026] How long a code works and how many wrong tries lock it (dbo.Settings). For forgot password without
    /// an account: the API answers with the same numbers as a real code. Reads only.
    /// </summary>
    public Task<SqlResult<StepAnswer>> CodeRulesAsync(string domain, CancellationToken ct) =>
        db.ExecuteAsync<StepAnswer>(domain, Sp, "code-rules", new { }, ct);

    /// <summary>OK with userId + purpose; AUTH_CODE_WRONG with triesLeft; or EXPIRED / LOCKED / INVALID.</summary>
    public Task<SqlResult<StepAnswer>> CheckCodeAsync(string domain, Guid challengeId, string codeHash, CancellationToken ct) =>
        db.ExecuteAsync<StepAnswer>(domain, Sp, "code-check", new { challengeId, codeHash }, ct);

    /// <summary>First own password or forgotten-password reset; every session of the person ends (endedSessionIds).</summary>
    public Task<SqlResult<StepAnswer>> SetPasswordAsync(string domain, Guid challengeId, string passwordHash, MailPacket? mail,
                                                        string? ipAddress, CancellationToken ct) =>
        db.ExecuteAsync<StepAnswer>(domain, Sp, "password-set", new { challengeId, passwordHash, mail, ipAddress }, ct);

    /// <summary>[20-12-2026] Own change (Profile): THIS session stays, every other one of the person ends (endedSessionIds).</summary>
    public Task<SqlResult<StepAnswer>> ChangePasswordAsync(string domain, int userId, Guid sessionId, string passwordHash, MailPacket mail,
                                                           string? ipAddress, CancellationToken ct) =>
        db.ExecuteAsync<StepAnswer>(domain, Sp, "password-change", new { userId, sessionId, passwordHash, mail, ipAddress }, ct);
}
