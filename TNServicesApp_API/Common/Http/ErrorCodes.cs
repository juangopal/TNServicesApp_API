using System.Collections.Frozen;

namespace TNServicesApp_API.Common.Http;

/// <summary>
/// Stable, machine-readable error codes shared with the front end.
/// Messages are written once here (never raw SQL / exception text).
/// [16-12-2026] The app shows them as they are, so: plain words, what happened and what to do next. No computer terms.
/// </summary>
public static class ErrorCodes
{
    public const string Ok = "OK";

    // ── request ──
    public const string ValidationFailed = "VALIDATION_FAILED";
    public const string InvalidInput = "INVALID_INPUT";
    public const string NotFound = "NOT_FOUND";
    public const string MethodNotAllowed = "METHOD_NOT_ALLOWED";
    public const string PayloadTooLarge = "PAYLOAD_TOO_LARGE";
    public const string RateLimited = "RATE_LIMITED";
    public const string CsrfInvalid = "CSRF_INVALID";
    public const string Duplicate = "DUPLICATE";
    public const string InvalidLookup = "INVALID_LOOKUP";

    // ── auth ──
    public const string AuthRequired = "AUTH_REQUIRED";
    public const string Forbidden = "FORBIDDEN";
    public const string InvalidCredentials = "AUTH_INVALID_CREDENTIALS";
    public const string AccountLocked = "AUTH_ACCOUNT_LOCKED";
    public const string AccountInactive = "AUTH_ACCOUNT_INACTIVE";
    public const string AccountStatusUnknown = "AUTH_ACCOUNT_STATUS_UNKNOWN";
    public const string DomainForbidden = "AUTH_DOMAIN_FORBIDDEN";
    public const string DomainUnavailable = "AUTH_DOMAIN_UNAVAILABLE";

    // ── session ──
    public const string SessionExpired = "SESSION_EXPIRED";
    public const string SessionReplaced = "SESSION_REPLACED";
    public const string SessionRevoked = "SESSION_REVOKED";
    public const string SessionEnded = "SESSION_ENDED";
    public const string SessionInvalid = "SESSION_INVALID";

    // ── files ──
    public const string FileNotFound = "FILE_NOT_FOUND";
    public const string FileTypeNotAllowed = "FILE_TYPE_NOT_ALLOWED";
    public const string FileEmpty = "FILE_EMPTY";
    public const string StorageNotConfigured = "STORAGE_NOT_CONFIGURED";
    public const string StorageUnavailable = "STORAGE_UNAVAILABLE";
    public const string StorageLimitReached = "STORAGE_LIMIT_REACHED";   // [16-12-2026]
    public const string FileTooLarge = "FILE_TOO_LARGE";                  // [16-12-2026]

    // ── server ──
    public const string DbError = "DB_ERROR";
    public const string ServerError = "SERVER_ERROR";
    public const string ServiceUnavailable = "SERVICE_UNAVAILABLE";

    private static readonly FrozenDictionary<string, (int Status, string Message)> Map =
        new Dictionary<string, (int, string)>
        {
            [Ok] = (200, "Success."),
            [ValidationFailed] = (400, "Some details are missing or not correct. Please check them and try again."),
            [InvalidInput] = (400, "We couldn't understand what was sent. Please check it and try again."),
            [NotFound] = (404, "We couldn't find what you're looking for."),
            [MethodNotAllowed] = (405, "This action isn't possible here."),
            [PayloadTooLarge] = (413, "This is too large to send. Please use something smaller."),
            [RateLimited] = (429, "That was a lot of tries in a short time. Please wait a minute and try again."),
            [CsrfInvalid] = (400, "This page has been open for too long. Please reload it and try again."),
            [Duplicate] = (409, "This record already exists."),
            [InvalidLookup] = (400, "One of your choices isn't available. Please choose again."),

            [AuthRequired] = (401, "Please sign in to continue."),
            [Forbidden] = (403, "You don't have permission to do this."),
            [InvalidCredentials] = (401, "The e-mail or password is not correct."),
            [AccountLocked] = (423, "Too many wrong passwords. To protect your account, sign-in is paused for a while. Please try again in about 15 minutes."),
            [AccountInactive] = (403, "Your account is inactive. Please contact the administrator."),
            [AccountStatusUnknown] = (503, "Sign-in is temporarily unavailable. Please contact the administrator."),
            [DomainForbidden] = (403, "Your account doesn't have access to this service."),
            [DomainUnavailable] = (403, "This service isn't available yet."),

            [SessionExpired] = (401, "Your sign-in time is over. Please sign in again."),
            [SessionReplaced] = (401, "You were signed out because your account was signed in on another device."),
            [SessionRevoked] = (401, "You were signed out by the system. Please sign in again."),
            [SessionEnded] = (401, "You have been signed out."),
            [SessionInvalid] = (401, "You're no longer signed in. Please sign in again."),

            [FileNotFound] = (404, "This file doesn't exist any more."),
            // [16-12-2026] says what works; keep in step with FileRules.cs
            [FileTypeNotAllowed] = (415, "This file can't be used. Allowed: PDF, JPG, PNG, Word (.docx) and Excel (.xlsx) without macros."),
            [FileTooLarge] = (413, "The file is larger than 10 MB."),
            [FileEmpty] = (400, "The file is empty."),
            [StorageNotConfigured] = (503, "Files can't be used yet. Please contact the administrator."),
            [StorageUnavailable] = (503, "We can't reach the file storage right now. Please try again in a few minutes."),
            [StorageLimitReached] = (409, "The limit for files is used up for now. Please contact the administrator."),   // [16-12-2026]

            [DbError] = (500, "Something went wrong on our side. Please try again."),
            [ServerError] = (500, "Something went wrong on our side. Please try again."),
            [ServiceUnavailable] = (503, "The service isn't available right now. Please try again in a few minutes."),
        }.ToFrozenDictionary(StringComparer.Ordinal);

    public static int StatusFor(string? code) =>
        code is not null && Map.TryGetValue(code, out var v) ? v.Status : 400;

    public static string MessageFor(string? code) =>
        code is not null && Map.TryGetValue(code, out var v) ? v.Message : "That didn't work. Please try again.";
}
