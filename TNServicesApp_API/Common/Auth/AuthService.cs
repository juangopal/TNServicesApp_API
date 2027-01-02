using System.Collections.Concurrent;
using System.Diagnostics;   // [17-12-2026] Stopwatch: forgot-password answers take the same time
using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using TNServicesApp_API.Common.Configuration;
using TNServicesApp_API.Common.Data;
using TNServicesApp_API.Common.Http;
using TNServicesApp_API.Common.Mail;
using TNServicesApp_API.Common.Realtime;
using TNServicesApp_API.Common.Security;

namespace TNServicesApp_API.Common.Auth;

/// <param name="Message">A message for this one case (e.g. the tries left); null = the code's own message.</param>
public readonly record struct AuthOutcome(string Code, SignInStep? Step = null, IssuedToken? Token = null, string? Message = null)
{
    public bool Succeeded => Code == ErrorCodes.Ok;
}

/// <summary>[20-12-2026] Done = ended (or nothing to end); NotThisTab = the cookie holds another tab's sign-in: nothing ended,
/// cookies kept; Unavailable = the database could not be reached (the app retries).</summary>
public enum LogoutResult { Done, NotThisTab, Unavailable }

public interface IAuthService
{
    Task<AuthOutcome> LoginAsync(LoginRequest request, HttpContext http, CancellationToken ct);
    Task<AuthOutcome> VerifyCodeAsync(CodeRequest request, HttpContext http, CancellationToken ct);      // [17-12-2026]
    Task<AuthOutcome> ResendCodeAsync(HttpContext http, CancellationToken ct);                          // [17-12-2026]
    Task<AuthOutcome> SetPasswordAsync(NewPasswordRequest request, HttpContext http, CancellationToken ct); // [17-12-2026]
    Task<AuthOutcome> ForgotAsync(ForgotRequest request, HttpContext http, CancellationToken ct);       // [17-12-2026]
    Task<AuthOutcome> ChangePasswordAsync(ChangePasswordRequest request, ClaimsPrincipal user, HttpContext http, CancellationToken ct); // [20-12-2026]
    Task<AuthOutcome> RefreshAsync(ClaimsPrincipal user, HttpContext http, CancellationToken ct);
    /// <returns>[16-12-2026] false = the database couldn't be reached, so the session row is still open (caller should retry).</returns>
    Task<LogoutResult> LogoutAsync(HttpContext http);   // [20-12-2026] was bool: + NotThisTab
    SessionInfo? GetSession(ClaimsPrincipal user);
}

/// <summary>
/// The single sign-in for every domain. The chosen domain decides WHICH database is used (each has its own dbo.Users
/// and dbo.UserSessions). [17-12-2026] Rewritten for dbo.TNS_SP_Auth (the old TNS_006 / TNS_007 were removed):
/// - password right -> Coordinator / Staff: signed in (first time: an own password first);
///   Developer / Super Admin / Admin: a 6-digit code is mailed and the sign-in finishes only with it (then, the first
///   time, an own password)
/// - forgot password: e-mail -> code -> new password -> sign in again; the same answer whether the e-mail has an
///   account or not
/// - one active session per person (the database ends the older one; its browser is told at once)
/// - lockout after repeated wrong passwords; the same answer and similar timing for "unknown e-mail" and "wrong password"
/// - an account's state (switched off, expired mailed password) is told only AFTER the right password
/// Between the steps the browser holds the step in an encrypted, time-limited HttpOnly cookie (<see cref="Step"/>).
/// </summary>
public sealed class AuthService(
    AuthStore store,
    IDomainRegistry domains,
    IJwtTokenService jwt,
    IPasswordHasher<object> hasher,
    ISessionValidator sessions,
    IRealtimeNotifier realtime,
    MailOutbox outbox,
    MailHeadings headings,   // [27-12-2026] the domain's heading on top of every mail (Government of Tamil Nadu / service / title)
    MailMonitor mailMonitor,   // [19-12-2026] no code is made while its mail can't go out
    DataCrypto crypto,
    LoginThrottle throttle,
    IDataProtectionProvider protection,
    IOptions<JwtOptions> jwtOptions,
    ILogger<AuthService> logger) : IAuthService
{
    // Verified against when the user does not exist so response time doesn't reveal it.
    private static readonly Lazy<string> DummyHash = new(() => new PasswordHasher<object>().HashPassword(new object(), Guid.NewGuid().ToString()));

    // [17-12-2026] roles 1-3 (Developer, Super Admin, Admin) get a mail code at every sign-in. [25-12-2026] change 032: + the Gate
    // Officer (6: sees Selected students' and their families' photos); TNS_SP_Auth asks the same (only roles 4 and 5 may skip it)
    private static bool NeedsCode(byte roleId) => roleId is <= 3 or 6;
    private const int DefaultCodeMinutes = 10, DefaultCodeTries = 5;   // dbo.Settings CodeMinutes / CodeMaxWrongTries defaults
    private static readonly TimeSpan StepLifetime = TimeSpan.FromMinutes(30);   // = how old a sign-in step session-start accepts

    // [17-12-2026] Forgot password: no answer comes sooner than this (see SteadyAsync). A real e-mail takes about 20-60 ms.
    private static readonly TimeSpan ResetAnswerTime = TimeSpan.FromMilliseconds(600);
    // [17-12-2026] every step cookie holds this many characters (see SaveStep); a step needs about 130
    private const int StepTextLength = 256;

    // [17-12-2026] the code mail says how long the code works before the database answers; the last answer is kept
    private static readonly ConcurrentDictionary<string, int> CodeMinutes = new(StringComparer.Ordinal);

    private readonly int _warningSeconds = (int)Math.Round(jwtOptions.Value.WarningBeforeExpiryMinutes * 60);
    private readonly ITimeLimitedDataProtector _steps = protection.CreateProtector("TNS.Auth.SignInStep.v1").ToTimeLimitedDataProtector();

    /// <summary>
    /// [17-12-2026] The sign-in step a browser is in (kept in its encrypted cookie).
    /// D domain, C step id (dbo.MailCodes.ChallengeId), U user id, P purpose (sign-in | reset), K what the browser sends
    /// next (code | password), T wrong codes typed, E when the code stops working (Unix seconds), M wrong codes that
    /// lock it (dbo.Settings).
    /// U = 0: a forgot-password step without a usable code (no switched-on account behind the e-mail, the hourly code
    /// limit reached, or its code ended by a newer request). Nothing can finish it, and it answers exactly like a real
    /// step (T, E, M), so nobody learns which e-mails have an account.
    /// [17-12-2026] The name and the masked e-mail are no longer kept: a step without an account made a shorter cookie.
    /// </summary>
    private sealed record Step(string D, Guid C, int U, string P, string K, int T = 0, long E = 0, int M = 0);

    // ── sign-in ──────────────────────────────────────────────────────────

    public async Task<AuthOutcome> LoginAsync(LoginRequest request, HttpContext http, CancellationToken ct)
    {
        var domain = request.Domain;
        if (!domains.IsEnabled(domain)) return new(ErrorCodes.DomainUnavailable);

        var login = request.Username.Trim().ToLowerInvariant();
        if (throttle.IsLocked(domain, login)) return new(ErrorCodes.AccountLocked);

        var found = await store.FindAsync(domain, login, ct);
        if (!found.IsSuccess && found.Code != ErrorCodes.NotFound) return new(ErrorCodes.DbError);
        var account = found.IsSuccess ? found.Data : null;

        if (!PasswordMatches(account?.PasswordHash, request.Password))
            return new(throttle.RegisterFailure(domain, login) ? ErrorCodes.AccountLocked : ErrorCodes.InvalidCredentials);

        // Password proven: now it is safe to tell the account's state.
        throttle.Reset(domain, login);
        // [17-12-2026] an unfinished older step ends. [20-12-2026] THIS tab's only; then this sign-in gets its own tab key
        AuthCookies.ClearStep(http, TabKey.From(http.Request));
        TabKey.Start(http);
        var a = account!;
        if (!a.IsActive) return new(ErrorCodes.AccountInactive, Message: ErrorCodes.InactiveMessage(a.InactiveReason));
        if (a.MustChangePassword && a.TempPasswordExpiresAt <= DateTimeOffset.UtcNow) return new(ErrorCodes.TempPasswordExpired);

        if (!NeedsCode(a.RoleId) && !a.MustChangePassword) return await StartSessionAsync(domain, a, challengeId: null, http, ct);   // [25-12-2026] NeedsCode
        // [20-12-2026] a step follows (mail code / own password): say NOW, not after it, when this browser holds too many accounts
        if (IsFull(await BrowserSignInsAsync(http, ct), domain, a.UserId)) return new(ErrorCodes.TooManySignIns);
        if (NeedsCode(a.RoleId)) return await SendCodeAsync(domain, a, CodePurpose.SignIn, MaskEmail(a.Email), http, ct);   // [25-12-2026] NeedsCode

        // Coordinator / Staff, first sign-in: a step without a code (the right mailed password is the proof)
        var challengeId = Guid.NewGuid();
        var step = await store.CreateCodeAsync(domain, a.UserId, CodePurpose.SignIn, challengeId, codeHash: null, mail: null, ClientInfo.GetIp(http), ct);
        if (!step.IsSuccess) return new(step.Code);
        SaveStep(http, new Step(domain, challengeId, a.UserId, CodePurpose.SignIn, SignInNext.Password));   // [17-12-2026] no name kept
        return Next(new SignInStep(SignInNext.Password, Purpose: CodePurpose.SignIn));
    }

    /// <summary>[17-12-2026] The 6-digit code of a top-role sign-in or of forgot password.</summary>
    public async Task<AuthOutcome> VerifyCodeAsync(CodeRequest request, HttpContext http, CancellationToken ct)
    {
        var step = ReadStep(http);
        if (step is not { K: SignInNext.Code }) return new(ErrorCodes.CodeInvalid);

        // [17-12-2026] forgot password: its own path, and every answer takes the same time
        return step.P == CodePurpose.Reset
            ? await SteadyAsync(() => CheckResetCodeAsync(step, request.Code, http, ct))
            : await CheckSignInCodeAsync(step, request.Code, http, ct);
    }

    /// <summary>
    /// [17-12-2026] Forgot password. Every answer saves the step again, so each one sets the same cookie. A code the
    /// database no longer knows (a newer request ended it) turns the step into one without a code; it goes on counting.
    /// </summary>
    private async Task<AuthOutcome> CheckResetCodeAsync(Step step, string code, HttpContext http, CancellationToken ct)
    {
        if (step.U != 0)
        {
            var check = await store.CheckCodeAsync(step.D, step.C, crypto.CodeHash(step.C, code), ct);
            if (check.IsSuccess)
            {
                SaveStep(http, step with { K = SignInNext.Password });
                return Next(new SignInStep(SignInNext.Password, Purpose: CodePurpose.Reset));
            }
            if (check.Code != ErrorCodes.CodeInvalid)
            {
                // the wrong codes so far are kept, so the step goes on the same way if it ever loses its code
                var tries = check.Code switch
                {
                    ErrorCodes.CodeLocked => step.M,
                    ErrorCodes.CodeWrong => step.M - (check.Data?.TriesLeft ?? 0),
                    _ => step.T,   // expired, or the database couldn't be reached
                };
                SaveStep(http, step with { T = tries });
                return CodeFailure(check);
            }
            step = step with { U = 0 };
        }

        // No usable code: answered exactly like dbo.TNS_SP_Auth 'code-check' answers a wrong code (time over first, then locked)
        if (DateTimeOffset.UtcNow.ToUnixTimeSeconds() >= step.E)
        {
            SaveStep(http, step);
            return new(ErrorCodes.CodeExpired);
        }
        var wrong = Math.Min(step.T + 1, step.M);
        SaveStep(http, step with { T = wrong });
        return wrong >= step.M
            ? new(ErrorCodes.CodeLocked)
            : new(ErrorCodes.CodeWrong, Message: ErrorCodes.CodeWrongMessage(step.M - wrong));
    }

    /// <summary>[17-12-2026] The mailed code of a Developer / Super Admin / Admin sign-in (the password was right).</summary>
    private async Task<AuthOutcome> CheckSignInCodeAsync(Step step, string code, HttpContext http, CancellationToken ct)
    {
        var check = await store.CheckCodeAsync(step.D, step.C, crypto.CodeHash(step.C, code), ct);
        if (!check.IsSuccess)
        {
            if (check.Code == ErrorCodes.CodeInvalid) AuthCookies.ClearStep(http, TabKey.Of(http));   // [20-12-2026] this tab's step
            return CodeFailure(check);
        }

        // A top role's sign-in: the code is proven. The first sign-in still needs an own password.
        var found = await store.FindByIdAsync(step.D, step.U, withHash: false, ct);
        if (found.Data is not { } a) return EndStep(http, found.Code == ErrorCodes.NotFound ? ErrorCodes.CodeInvalid : ErrorCodes.DbError);
        if (!a.IsActive) return EndStep(http, ErrorCodes.AccountInactive, ErrorCodes.InactiveMessage(a.InactiveReason));
        if (a.MustChangePassword)
        {
            SaveStep(http, step with { K = SignInNext.Password });
            return Next(new SignInStep(SignInNext.Password, Purpose: CodePurpose.SignIn));
        }
        return await StartSessionAsync(step.D, a, step.C, http, ct);
    }

    /// <summary>[17-12-2026] A new code for the same step (the old one stops working).</summary>
    public async Task<AuthOutcome> ResendCodeAsync(HttpContext http, CancellationToken ct)
    {
        var step = ReadStep(http);
        if (step is not { K: SignInNext.Code }) return new(ErrorCodes.CodeInvalid);
        return step.P == CodePurpose.Reset
            ? await SteadyAsync(() => ResendAsync(step, http, ct))   // [17-12-2026] forgot password: the same time
            : await ResendAsync(step, http, ct);
    }

    private async Task<AuthOutcome> ResendAsync(Step step, HttpContext http, CancellationToken ct)
    {
        // [19-12-2026] mail service down: one plain answer for every step, also a forgot-password step without an account
        // (so it reveals nothing); the step stays, the person can ask again later
        if (!await mailMonitor.CanSendAsync()) return new(ErrorCodes.MailUnavailable);

        var sent = step.U == 0 ? new AuthOutcome(ErrorCodes.CodeInvalid) : await NewCodeAsync(step, http, ct);
        if (sent.Succeeded || sent.Code == ErrorCodes.DbError) return sent;
        // [17-12-2026] forgot password: no code went out (no account, switched off, the hourly limit, a newer request),
        // but nothing may tell why: the step goes on without a code, with the same answer as a sent code
        if (step.P == CodePurpose.Reset) return await StepWithoutCodeAsync(http, step, sentTo: null, ct);
        return sent.Code is ErrorCodes.CodeInvalid or ErrorCodes.AccountInactive ? EndStep(http, sent.Code, sent.Message) : sent;
    }

    /// <summary>
    /// [17-12-2026] A new code for the step's person. The name for the mail is read fresh (a switched-off person gets no
    /// code). On failure the cookie is left alone: the caller decides.
    /// </summary>
    private async Task<AuthOutcome> NewCodeAsync(Step step, HttpContext http, CancellationToken ct)
    {
        var found = await store.FindByIdAsync(step.D, step.U, withHash: false, ct);
        if (found.Data is not { } a) return new(found.Code == ErrorCodes.NotFound ? ErrorCodes.CodeInvalid : ErrorCodes.DbError);
        if (!a.IsActive) return new(ErrorCodes.AccountInactive, Message: ErrorCodes.InactiveMessage(a.InactiveReason));

        var newId = Guid.NewGuid();
        var code = NewCode();
        var mail = outbox.Pack(CodeMail(await headings.ForAsync(step.D, ct), step.P, a.Name, code, CodeMinutes.GetValueOrDefault(step.D, DefaultCodeMinutes), http));   // [27-12-2026] + heading
        var sent = await store.ResendCodeAsync(step.D, step.C, newId, crypto.CodeHash(newId, code), mail, ct);
        if (!sent.IsSuccess) return new(CodeAnswer(sent.Code));

        outbox.Wake();
        return SaveCodeStep(http, step with { C = newId }, sent.Data, sentTo: null);   // the page keeps showing where it went
    }

    /// <summary>[17-12-2026] The own password: the first one (then signed in) or after forgot password (then sign in again).</summary>
    public async Task<AuthOutcome> SetPasswordAsync(NewPasswordRequest request, HttpContext http, CancellationToken ct)
    {
        var step = ReadStep(http);
        if (step is not { K: SignInNext.Password } || step.U == 0) return new(ErrorCodes.CodeInvalid);

        var found = await store.FindByIdAsync(step.D, step.U, withHash: true, ct);
        if (found.Data is not { } a) return EndStep(http, found.Code == ErrorCodes.NotFound ? ErrorCodes.CodeInvalid : ErrorCodes.DbError);
        if (!a.IsActive) return EndStep(http, ErrorCodes.AccountInactive, ErrorCodes.InactiveMessage(a.InactiveReason));
        if (PasswordMatches(a.PasswordHash, request.Password)) return new(ErrorCodes.PasswordSame);

        var hash = hasher.HashPassword(new object(), request.Password);
        var mail = outbox.Pack(EmailTemplates.PasswordChanged(await headings.ForAsync(step.D, ct), a.Name, DateTime.UtcNow, ClientInfo.DescribeDevice(http), ClientInfo.GetIp(http)));   // [27-12-2026] + heading
        var saved = await store.SetPasswordAsync(step.D, step.C, hash, mail, ClientInfo.GetIp(http), ct);
        if (!saved.IsSuccess) return saved.Code == ErrorCodes.CodeInvalid ? EndStep(http, saved.Code) : new(saved.Code);

        outbox.Wake();
        // every other sign-in of this person has ended; [20-12-2026] they are told why (was SessionRevoked: "signed out by the system")
        await EndLiveAsync(saved.Data?.EndedSessionIds, ErrorCodes.SessionPasswordChanged);
        if (step.P == CodePurpose.Reset)
        {
            throttle.Reset(step.D, a.Email.Trim().ToLowerInvariant());   // [17-12-2026] earlier wrong passwords no longer lock the new one
            return EndStep(http, ErrorCodes.Ok, step: new SignInStep(SignInNext.SignIn));
        }
        return await StartSessionAsync(step.D, a, step.C, http, ct);
    }

    /// <summary>
    /// [20-12-2026] Profile: change my own password. The current password must be typed (a browser left open is not
    /// enough); wrong ones count toward the same lock as the sign-in, so it can't be guessed here instead. THIS tab stays
    /// signed in; every other sign-in of the person ends at once (told live why) and a "password changed" mail goes out.
    /// </summary>
    public async Task<AuthOutcome> ChangePasswordAsync(ChangePasswordRequest request, ClaimsPrincipal user, HttpContext http, CancellationToken ct)
    {
        if (user.GetDomain() is not { } domain || user.GetAccountId() is not { } userId || user.GetSessionId() is not { } sessionId)
            return new(ErrorCodes.SessionInvalid);

        var found = await store.FindByIdAsync(domain, userId, withHash: true, ct);
        if (found.Data is not { } a) return new(found.Code == ErrorCodes.NotFound ? ErrorCodes.SessionInvalid : ErrorCodes.DbError);
        var login = a.Email.Trim().ToLowerInvariant();
        if (throttle.IsLocked(domain, login)) return new(ErrorCodes.AccountLocked);
        if (!PasswordMatches(a.PasswordHash, request.CurrentPassword))
            return new(throttle.RegisterFailure(domain, login) ? ErrorCodes.AccountLocked : ErrorCodes.PasswordWrong);
        throttle.Reset(domain, login);
        if (PasswordMatches(a.PasswordHash, request.Password)) return new(ErrorCodes.PasswordSame);

        var ip = ClientInfo.GetIp(http);
        var mail = outbox.Pack(EmailTemplates.PasswordChanged(await headings.ForAsync(domain, ct), a.Name, DateTime.UtcNow, ClientInfo.DescribeDevice(http), ip));   // [27-12-2026] + heading
        var saved = await store.ChangePasswordAsync(domain, userId, sessionId, hasher.HashPassword(new object(), request.Password), mail, ip, ct);
        if (!saved.IsSuccess) return new(saved.Code);

        outbox.Wake();
        await EndLiveAsync(saved.Data?.EndedSessionIds, ErrorCodes.SessionPasswordChanged);
        return new(ErrorCodes.Ok);
    }

    /// <summary>
    /// [17-12-2026] Forgot password. The answer is the same whether the e-mail has a switched-on account or not: the same
    /// fields, the same cookie size, the same time (SteadyAsync), and later the same answers to codes.
    /// </summary>
    public Task<AuthOutcome> ForgotAsync(ForgotRequest request, HttpContext http, CancellationToken ct) =>
        SteadyAsync(() => StartResetAsync(request, http, ct));

    private async Task<AuthOutcome> StartResetAsync(ForgotRequest request, HttpContext http, CancellationToken ct)
    {
        var domain = request.Domain;
        if (!domains.IsEnabled(domain)) return new(ErrorCodes.DomainUnavailable);
        TabKey.Start(http);   // [20-12-2026] this reset's step cookie is named after its own tab key (two tabs never clash)

        // [19-12-2026] asked BEFORE the e-mail is looked up: the same answer for every address (reveals no account)
        if (!await mailMonitor.CanSendAsync()) return new(ErrorCodes.MailUnavailable);

        var email = request.Email.Trim().ToLowerInvariant();
        var masked = MaskEmail(email);
        var found = await store.FindAsync(domain, email, ct);
        if (!found.IsSuccess && found.Code != ErrorCodes.NotFound) return new(ErrorCodes.DbError);
        if (found.Data is { IsActive: true } a)
        {
            var sent = await SendCodeAsync(domain, a, CodePurpose.Reset, masked, http, ct);
            // [17-12-2026] anything else (the hourly limit, switched off a moment ago, ...) is answered like an unknown e-mail
            if (sent.Succeeded || sent.Code == ErrorCodes.DbError) return sent;
        }
        return await StepWithoutCodeAsync(http, new Step(domain, Guid.Empty, 0, CodePurpose.Reset, SignInNext.Code), masked, ct);
    }

    // ── session ──────────────────────────────────────────────────────────

    public async Task<AuthOutcome> RefreshAsync(ClaimsPrincipal user, HttpContext http, CancellationToken ct)
    {
        var oldSid = user.GetSessionId();
        var userId = user.GetAccountId();   // [17-12-2026] the number of dbo.Users (was the e-mail)
        var domain = user.GetDomain();
        var currentToken = AuthCookies.GetAuth(http.Request);   // [20-12-2026] this tab's own cookie (one per account)
        if (oldSid is null || userId is null || !domains.IsEnabled(domain) || string.IsNullOrEmpty(currentToken))
            return new(ErrorCodes.SessionInvalid);

        // Today's name and role go into the new token. (A new role, a switch-off or a new password has already ended the
        // session in the database, so session-refresh below refuses those.)
        var found = await store.FindByIdAsync(domain!, userId.Value, withHash: false, ct);
        if (found.Data is not { } a)
        {
            if (found.Code != ErrorCodes.NotFound) return new(ErrorCodes.DbError);
            sessions.MarkEnded([oldSid.Value], ErrorCodes.SessionRevoked);
            return new(ErrorCodes.SessionRevoked);
        }

        var newSid = Guid.NewGuid();
        // [20-12-2026] the same tab key as before (already checked for this request): duplicated tabs keep working
        // [02-01-2027] change 068: + today's sign-in length (Settings), read with the account just above
        var issued = jwt.Issue(Subject(a, domain!), newSid, user.FindFirstValue(TabKey.Claim)!, a.SessionMinutes);
        var refreshed = await store.RefreshSessionAsync(domain!, new SessionRefresh(oldSid.Value, TokenHasher.Sha256Hex(currentToken),
            newSid, TokenHasher.Sha256Hex(issued.Token), issued.ExpiresAtUtc, ClientInfo.GetIp(http)), ct);
        if (!refreshed.IsSuccess)
        {
            if (refreshed.Code == ErrorCodes.DbError) return new(ErrorCodes.DbError);   // keep the session; the user can try again
            var code = refreshed.Code.StartsWith("SESSION_", StringComparison.Ordinal) ? refreshed.Code : ErrorCodes.SessionInvalid;
            sessions.MarkEnded([oldSid.Value], code);
            return new(code);
        }

        sessions.MarkEnded([oldSid.Value], ErrorCodes.SessionEnded);   // the old token stops at once
        return new(ErrorCodes.Ok, new SignInStep(SignInNext.Done, ToSession(a.Name, a.Email, a.Role, domain!, issued.ExpiresAtUtc)), issued);
    }

    public async Task<LogoutResult> LogoutAsync(HttpContext http)
    {
        var token = AuthCookies.GetAuth(http.Request);   // [20-12-2026] this tab's own cookie: the browser's other accounts are untouched
        if (string.IsNullOrEmpty(token)) return LogoutResult.Done;   // [16-12-2026] nothing to end

        // Signature must be valid (lifetime may have passed) — forged tokens revoke nothing.
        var principal = await jwt.ReadIgnoringLifetimeAsync(token);
        var sid = principal?.GetSessionId();
        var domain = principal?.GetDomain();
        if (sid is null || !domains.IsEnabled(domain)) return LogoutResult.Done;   // [16-12-2026] forged/unknown: nothing to end
        // [20-12-2026] only the tab that owns this sign-in may end it (the cookie was found by its key; checked again here)
        if (!TabKey.Matches(principal!, TabKey.From(http.Request))) return LogoutResult.NotThisTab;

        var ended = true;
        try
        {
            // [16-12-2026] None: the sign-out is finished even when the browser is closed at this moment
            await store.EndSessionAsync(domain!, sid.Value, CancellationToken.None);
        }
        catch (DataAccessException)
        {
            // [16-12-2026] was "cookie cleared, row left open": now reported, so the app retries until the row is ended
            ended = false;
            logger.LogWarning("Logout could not end the session in the database");
        }

        sessions.MarkEnded([sid.Value], ErrorCodes.SessionEnded);
        await realtime.SessionEndedAsync(sid.Value, ErrorCodes.SessionEnded);
        return ended ? LogoutResult.Done : LogoutResult.Unavailable;
    }

    /// <summary>Current session from the (already DB-validated) token — no extra DB call.</summary>
    public SessionInfo? GetSession(ClaimsPrincipal user)
    {
        if (!long.TryParse(user.FindFirstValue("exp"), out var expUnix)) return null;
        return ToSession(user.FindFirstValue(AppClaims.Name) ?? "", user.FindFirstValue(AppClaims.Email) ?? "",
                         user.GetRole() ?? "", user.GetDomain() ?? "", DateTimeOffset.FromUnixTimeSeconds(expUnix).UtcDateTime);
    }

    // ── steps ────────────────────────────────────────────────────────────

    /// <summary>[17-12-2026] A new 6-digit code for a known, switched-on person: saved as a fingerprint, mailed encrypted.</summary>
    private async Task<AuthOutcome> SendCodeAsync(string domain, Account a, string purpose, string sentTo, HttpContext http, CancellationToken ct)
    {
        // [19-12-2026] mail service down (e.g. Brevo refuses this server's address): say so plainly instead of making a code
        // that never arrives (the person waited, asked again and was locked out by the hourly limit)
        if (!await mailMonitor.CanSendAsync()) return new(ErrorCodes.MailUnavailable);

        var challengeId = Guid.NewGuid();
        var code = NewCode();
        var mail = outbox.Pack(CodeMail(await headings.ForAsync(domain, ct), purpose, a.Name, code, CodeMinutes.GetValueOrDefault(domain, DefaultCodeMinutes), http));   // [27-12-2026] + heading

        var created = await store.CreateCodeAsync(domain, a.UserId, purpose, challengeId, crypto.CodeHash(challengeId, code), mail, ClientInfo.GetIp(http), ct);
        if (!created.IsSuccess) return new(CodeAnswer(created.Code));

        outbox.Wake();   // the code mail goes out now, not at the sender's next round
        return SaveCodeStep(http, new Step(domain, challengeId, a.UserId, purpose, SignInNext.Code), created.Data, sentTo);
    }

    /// <summary>
    /// [17-12-2026] Saves a step that waits for a mailed code, with the database's numbers (how long it works, how many
    /// wrong tries lock it), and answers it. The same for a real code and for a forgot-password step without one.
    /// </summary>
    private AuthOutcome SaveCodeStep(HttpContext http, Step step, StepAnswer? numbers, string? sentTo)
    {
        if (numbers?.Minutes is { } m) CodeMinutes[step.D] = m;
        var minutes = numbers?.Minutes ?? DefaultCodeMinutes;
        SaveStep(http, step with
        {
            K = SignInNext.Code,
            T = 0,
            E = DateTimeOffset.UtcNow.AddMinutes(minutes).ToUnixTimeSeconds(),
            M = numbers?.MaxTries ?? DefaultCodeTries,
        });
        return Next(new SignInStep(SignInNext.Code, Minutes: minutes, SentTo: sentTo, Purpose: step.P));
    }

    /// <summary>
    /// [17-12-2026] Forgot password with no code to send (see <see cref="Step"/>, U = 0): a new step id and the real
    /// code numbers from dbo.Settings, so the step looks and behaves exactly like one whose code was mailed.
    /// </summary>
    private async Task<AuthOutcome> StepWithoutCodeAsync(HttpContext http, Step step, string? sentTo, CancellationToken ct)
    {
        var numbers = await store.CodeRulesAsync(step.D, ct);
        if (!numbers.IsSuccess) return new(ErrorCodes.DbError);
        return SaveCodeStep(http, step with { C = Guid.NewGuid(), U = 0 }, numbers.Data, sentTo);
    }

    /// <summary>
    /// [17-12-2026] Forgot password: every answer takes at least ResetAnswerTime. A real e-mail does more work (code,
    /// mail) than one without an account; without this the time taken would show which e-mails have an account.
    /// The wait holds no thread.
    /// </summary>
    private static async Task<AuthOutcome> SteadyAsync(Func<Task<AuthOutcome>> work)
    {
        var started = Stopwatch.GetTimestamp();
        var outcome = await work();
        var wait = ResetAnswerTime - Stopwatch.GetElapsedTime(started);
        if (wait > TimeSpan.Zero) await Task.Delay(wait);
        return outcome;
    }

    /// <summary>Signs in: token, session row (the older session ends), cookies are set by the controller.</summary>
    private async Task<AuthOutcome> StartSessionAsync(string domain, Account a, Guid? challengeId, HttpContext http, CancellationToken ct)
    {
        // [20-12-2026] the sign-in belongs to the tab whose key was made when it started (TabKey.Start, shown by the tab since)
        if (TabKey.Of(http) is not { } key) return EndStep(http, ErrorCodes.CodeInvalid);
        // [20-12-2026] several people may be signed in in this browser (one cookie each), up to AuthCookies.MaxSignIns
        var browser = await BrowserSignInsAsync(http, ct);
        if (IsFull(browser, domain, a.UserId)) return new(ErrorCodes.TooManySignIns);

        var sessionId = Guid.NewGuid();
        var issued = jwt.Issue(Subject(a, domain), sessionId, TokenHasher.Sha256Hex(key), a.SessionMinutes);   // [02-01-2027] change 068: + the sign-in length
        var device = ClientInfo.DescribeDevice(http);
        var ip = ClientInfo.GetIp(http);

        var started = await store.StartSessionAsync(domain, new SessionStart(a.UserId, sessionId, TokenHasher.Sha256Hex(issued.Token),
            issued.ExpiresAtUtc, device, ClientInfo.GetUserAgent(http), ip, challengeId), ct);
        AuthCookies.ClearStep(http, key);   // [20-12-2026] this tab's step
        if (!started.IsSuccess) return new(started.Code == ErrorCodes.NotFound ? ErrorCodes.CodeInvalid : started.Code);

        // The person's older session ended in the same transaction (one session per person): close those tabs now.
        // [20-12-2026] owner: ONLY the same person's older sign-in ends; other people signed in in this browser stay. Was it
        // in this browser (its cookie came along)? Then its tab hears "signed in again on another tab", else "another device".
        var ended = started.Data?.EndedSessionIds ?? [];
        Guid[] here = [.. ended.Where(id => browser.Exists(s => s.Sid == id))];
        await EndLiveAsync(here, ErrorCodes.SessionOtherTab);
        await EndLiveAsync([.. ended.Except(here)], ErrorCodes.SessionReplaced);

        // [22-12-2026] no "New sign-in" e-mail any more (owner: it was only to test mailing; mail works smoothly now)

        // [20-12-2026] the controller adds this tab's key to the answer (every step answer carries it)
        return new(ErrorCodes.Ok, new SignInStep(SignInNext.Done, ToSession(a.Name, a.Email, a.Role, domain, issued.ExpiresAtUtc)), issued);
    }

    /// <summary>
    /// [20-12-2026] The live sign-ins this browser holds: one cookie per account, any domain. Dead ones (ended, expired,
    /// forged) are removed from the browser in this answer, so its requests stay small. Replaces "end the browser's
    /// previous sign-in" (owner: several people may be signed in in one browser; only the same person replaces itself).
    /// </summary>
    private async Task<List<(string Domain, int UserId, Guid Sid)>> BrowserSignInsAsync(HttpContext http, CancellationToken ct)
    {
        var live = new List<(string Domain, int UserId, Guid Sid)>();
        foreach (var (name, token) in AuthCookies.AllAuth(http.Request))
        {
            var p = await jwt.ReadIgnoringLifetimeAsync(token);   // signature checked: a forged cookie counts as nothing
            if (p?.GetDomain() is { } d && p.GetAccountId() is { } id && p.GetSessionId() is { } sid)
            {
                var check = await sessions.CheckAsync(d, sid, ct);   // cached 10 s; an expired sign-in is not active
                // a database outage proves nothing: the cookie is kept and counted
                if (check.IsActive || check.Code == ErrorCodes.ServiceUnavailable) { live.Add((d, id, sid)); continue; }
            }
            AuthCookies.Remove(http.Response, name);
        }
        return live;
    }

    /// <summary>[20-12-2026] true = MaxSignIns OTHER accounts are live here (the person signing in again doesn't count: theirs ends now).</summary>
    private static bool IsFull(List<(string Domain, int UserId, Guid Sid)> browser, string domain, int userId) =>
        browser.Count(s => s.Domain != domain || s.UserId != userId) >= AuthCookies.MaxSignIns;

    /// <summary>Sessions the database just ended: refused at once here, and their open browsers are told live.</summary>
    // [18-12-2026] the steps moved to RealtimeNotifier.SessionsEndedAsync (User management uses them too)
    private Task EndLiveAsync(Guid[]? sessionIds, string code) => realtime.SessionsEndedAsync(sessionIds ?? [], code);

    // [17-12-2026] padded to one length: the user id has more digits than the 0 of a step without an account, and the
    // cookie's size must not show that (JSON allows the trailing spaces)
    private void SaveStep(HttpContext http, Step step) =>
        // [20-12-2026] named after this sign-in's tab key: two tabs can be halfway through a sign-in at once
        AuthCookies.SetStep(http.Response, TabKey.Of(http)!, _steps.Protect(JsonSerializer.Serialize(step).PadRight(StepTextLength), StepLifetime), StepLifetime);

    /// <returns>null when there is no step, it is older than 30 minutes, was changed, or its service is off.</returns>
    private Step? ReadStep(HttpContext http)
    {
        var raw = AuthCookies.GetStep(http.Request, TabKey.Of(http));   // [20-12-2026] this tab's step
        if (string.IsNullOrEmpty(raw)) return null;
        try
        {
            var step = JsonSerializer.Deserialize<Step>(_steps.Unprotect(raw));
            return step is not null && domains.IsEnabled(step.D) ? step : null;
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Ends the browser's step (its cookie) and answers.</summary>
    private static AuthOutcome EndStep(HttpContext http, string code, string? message = null, SignInStep? step = null)
    {
        AuthCookies.ClearStep(http, TabKey.Of(http));   // [20-12-2026] this tab's step
        return new(code, step, Message: message);
    }

    private static AuthOutcome Next(SignInStep step) => new(ErrorCodes.Ok, step);

    /// <summary>[17-12-2026] A refused code: a wrong one tells the tries left.</summary>
    private static AuthOutcome CodeFailure(SqlResult<StepAnswer> check) =>
        check.Code == ErrorCodes.CodeWrong ? new(check.Code, Message: ErrorCodes.CodeWrongMessage(check.Data?.TriesLeft)) : new(check.Code);

    /// <summary>The procedure's RATE_LIMITED on codes has its own message (an hour, not a minute).</summary>
    private static string CodeAnswer(string code) => code == ErrorCodes.RateLimited ? ErrorCodes.CodeLimit : code;

    // [27-12-2026] + h: the domain's mail heading
    private static MailContent CodeMail(MailHeading h, string purpose, string name, string code, int minutes, HttpContext http) =>
        purpose == CodePurpose.Reset
            ? EmailTemplates.ResetCode(h, name, code, minutes)
            : EmailTemplates.SignInCode(h, name, code, minutes, ClientInfo.DescribeDevice(http), ClientInfo.GetIp(http));

    // [24-12-2026] internal: the ceremony-rules code (EducationSetupController) is made the same way
    internal static string NewCode() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", CultureInfo.InvariantCulture);

    /// <summary>"name@example.com" -> "na**@example.com": enough to recognise one's own address, not to learn someone else's.
    /// [27-12-2026] made-up example address (was a real-looking Gmail address; the code is pushed to GitHub).
    /// [25-12-2026] internal (was private): the family's e-mail is masked the same way (change 035).</summary>
    internal static string MaskEmail(string email)
    {
        var at = email.IndexOf('@');
        if (at < 1) return "your e-mail";
        var keep = at > 2 ? 2 : 1;
        return email[..keep] + new string('*', Math.Max(2, at - keep)) + email[at..];
    }

    private static TokenSubject Subject(Account a, string domain) =>
        new(a.UserId.ToString(CultureInfo.InvariantCulture), a.Email, a.Name, a.Role, domain);

    /// <summary>Constant-ish time: a hash is always verified, even for unknown users.</summary>
    private bool PasswordMatches(string? storedHash, string password)
    {
        if (string.IsNullOrEmpty(storedHash))
        {
            hasher.VerifyHashedPassword(new object(), DummyHash.Value, password);
            return false;
        }
        try
        {
            return hasher.VerifyHashedPassword(new object(), storedHash, password) != PasswordVerificationResult.Failed;
        }
        catch (FormatException)
        {
            // Not an Identity hash (e.g. plain text typed into the table) → never accepted.
            logger.LogWarning("Stored password has an invalid hash format");
            hasher.VerifyHashedPassword(new object(), DummyHash.Value, password);
            return false;
        }
    }

    private SessionInfo ToSession(string name, string email, string role, string domain, DateTime expiresAt) =>
        new(name, email, role, domain, DateTime.SpecifyKind(expiresAt, DateTimeKind.Utc), _warningSeconds, Theme: null);
}
