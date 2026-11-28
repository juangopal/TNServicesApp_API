using System.Collections.Frozen;

namespace TNServicesApp_API.Common.Http;

/// <summary>
/// Stable, machine-readable error codes shared with the front end.
/// Messages are written once here (never raw SQL / exception text).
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
    public const string RoleEscalationDenied = "ROLE_ESCALATION_DENIED";
    public const string InvalidRole = "INVALID_ROLE";
    public const string DomainRequired = "DOMAIN_REQUIRED";
    public const string UserNotFound = "USER_NOT_FOUND";
    public const string WeakPassword = "WEAK_PASSWORD";
    public const string InvalidTheme = "INVALID_THEME";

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

    // ── server ──
    public const string DbError = "DB_ERROR";
    public const string ServerError = "SERVER_ERROR";
    public const string ServiceUnavailable = "SERVICE_UNAVAILABLE";

    private static readonly FrozenDictionary<string, (int Status, string Message)> Map =
        new Dictionary<string, (int, string)>
        {
            [Ok] = (200, "Success."),
            [ValidationFailed] = (400, "Some fields are invalid. Please check and try again."),
            [InvalidInput] = (400, "The request is invalid."),
            [NotFound] = (404, "The requested resource was not found."),
            [MethodNotAllowed] = (405, "This action is not allowed."),
            [PayloadTooLarge] = (413, "The request is too large."),
            [RateLimited] = (429, "Too many requests. Please wait a moment and try again."),
            [CsrfInvalid] = (400, "Your security token is missing or expired. Please refresh the page."),
            [Duplicate] = (409, "This record already exists."),
            [InvalidLookup] = (400, "One of the selected values is not valid."),

            [AuthRequired] = (401, "Please sign in to continue."),
            [Forbidden] = (403, "You do not have permission to perform this action."),
            [InvalidCredentials] = (401, "Invalid username or password."),
            [AccountLocked] = (423, "Too many failed attempts. Your account is temporarily locked."),
            [AccountInactive] = (403, "Your account is inactive. Please contact the administrator."),
            [AccountStatusUnknown] = (503, "Sign-in is temporarily unavailable. Please contact the administrator."),
            [DomainForbidden] = (403, "Your account does not have access to this service."),
            [DomainUnavailable] = (403, "This service is not available yet."),
            [RoleEscalationDenied] = (403, "You cannot assign a role equal to or higher than your own."),
            [InvalidRole] = (400, "The selected role is not valid."),
            [DomainRequired] = (400, "At least one service you manage must be granted."),
            [UserNotFound] = (404, "User not found."),
            [WeakPassword] = (400, "Password must be 8–128 characters with upper and lower case letters, a number and a symbol."),
            [InvalidTheme] = (400, "Theme must be light, dark or system."),

            [SessionExpired] = (401, "Your session has expired. Please sign in again."),
            [SessionReplaced] = (401, "You were signed out because your account was signed in on another device."),
            [SessionRevoked] = (401, "Your session was ended by the system. Please sign in again."),
            [SessionEnded] = (401, "You have been signed out."),
            [SessionInvalid] = (401, "Your session is not valid. Please sign in again."),

            [FileNotFound] = (404, "File not found."),
            [FileTypeNotAllowed] = (415, "This file type is not allowed."),
            [FileEmpty] = (400, "The file is empty."),
            [StorageNotConfigured] = (503, "File storage is not configured yet."),
            [StorageUnavailable] = (503, "File storage is temporarily unavailable. Please try again."),

            [DbError] = (500, "Something went wrong. Please try again."),
            [ServerError] = (500, "Something went wrong. Please try again."),
            [ServiceUnavailable] = (503, "The service is temporarily unavailable. Please try again."),
        }.ToFrozenDictionary(StringComparer.Ordinal);

    public static int StatusFor(string? code) =>
        code is not null && Map.TryGetValue(code, out var v) ? v.Status : 400;

    public static string MessageFor(string? code) =>
        code is not null && Map.TryGetValue(code, out var v) ? v.Message : "The request could not be completed.";

    /// <summary>Maps DB session RevokedReason → API code.</summary>
    public static string FromRevokedReason(string? reason) => reason switch
    {
        "new_login" => SessionReplaced,
        "expired" => SessionExpired,
        "logout" => SessionEnded,
        "refresh" => SessionInvalid,
        null => SessionInvalid,
        _ => SessionRevoked
    };
}
