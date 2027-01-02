namespace TNServicesApp_API.Common.Auth;

/// <summary>
/// [02-01-2027] New (owner: "i would like to see the faster response on applying user's prefered theme"): the signed-in
/// person's own light / dark theme, sent with the sign-in and page-load session answers, so the first screen is already
/// painted in it (before, it came later with the domain's profile and a dark user saw light first). Registered per
/// domain code (keyed service, like IMailTitleSource); a domain without one sends none (the browser keeps the default).
/// </summary>
public interface ISessionThemeSource
{
    /// <summary>light | dark | system, or null when it cannot be read (never throws: no theme is a normal answer).</summary>
    Task<string?> ThemeAsync(int accountId, CancellationToken ct);
}
