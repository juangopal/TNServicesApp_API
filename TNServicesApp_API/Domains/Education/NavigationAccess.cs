using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using TNServicesApp_API.Common.Http;
using TNServicesApp_API.Common.Security;
using TNServicesApp_API.Domains.Education.Repositories;

namespace TNServicesApp_API.Domains.Education;

/// <summary>
/// [01-01-2027] New (change 054). Which role has which menu page switched on (dbo.RoleNavPages, TNS_SP_Navigation access), kept in memory:
/// read once, read again after the Developer saves a change (<see cref="Forget"/>) and at least every 5 minutes. ONE API server
/// (DEPLOYMENT_GUIDE), so forgetting here is enough. Answers null when the database can't be read: the caller refuses (fail closed).
/// [02-01-2027] Change 063: the same answer also says, per role and page, whether the page's Download button is on
/// (dbo.RoleDownloadPages, Settings > Downloads per role): kept beside it, read and forgotten together (CanDownloadAsync).
/// </summary>
public sealed class NavigationAccess(IEducationRegistryRepository registry)
{
    private static readonly TimeSpan KeepFor = TimeSpan.FromMinutes(5);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile Kept? _kept;

    private sealed record Kept(HashSet<string> On, HashSet<string> Download, DateTime At);   // [02-01-2027] change 063: + Download

    public void Forget() => _kept = null;

    public async Task<bool?> AllowsAsync(string role, string page, CancellationToken ct) =>
        await LoadAsync(ct) is { } kept ? kept.On.Contains($"{role}|{page}") : null;   // [02-01-2027] change 063: the reading moved to LoadAsync

    /// <summary>[02-01-2027] Change 063: the page's Download button is on for the role. Never on for a page that is off for the role
    /// (TNS_SP_Navigation access lists only the pages that are on). null = the database can't be read.</summary>
    public async Task<bool?> CanDownloadAsync(string role, string page, CancellationToken ct) =>
        await LoadAsync(ct) is { } kept ? kept.Download.Contains($"{role}|{page}") : null;

    private async Task<Kept?> LoadAsync(CancellationToken ct)
    {
        var kept = _kept;
        if (kept is null || DateTime.UtcNow - kept.At > KeepFor)
        {
            await _gate.WaitAsync(ct);
            try
            {
                kept = _kept;
                if (kept is null || DateTime.UtcNow - kept.At > KeepFor)
                {
                    var r = await registry.NavigationAsync("access", new { }, ct);
                    if (!r.IsSuccess || r.Data.ValueKind != JsonValueKind.Array) return null;
                    var on = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var download = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // [02-01-2027] change 063
                    foreach (var e in r.Data.EnumerateArray())
                    {
                        var key = $"{e.GetProperty("role").GetString()}|{e.GetProperty("page").GetString()}";
                        on.Add(key);
                        if (e.TryGetProperty("download", out var d) && d.ValueKind == JsonValueKind.True) download.Add(key);   // [02-01-2027] change 063
                    }
                    _kept = kept = new Kept(on, download, DateTime.UtcNow);
                }
            }
            finally { _gate.Release(); }
        }
        return kept;
    }
}

/// <summary>
/// [01-01-2027] New (change 054). A route that belongs to ONE menu page: refused (403 FORBIDDEN) when the Developer switched that
/// page off for the person's role (Settings > Menus per role). It adds to [PermissionAccess], never widens it. Database unreadable:
/// 503, refused. Used only where the page owns its routes; data shared by several pages stays guarded by role + area as before.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class NavPageAttribute(string page) : Attribute, IAsyncAuthorizationFilter
{
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var user = context.HttpContext.User;
        if (user.Identity?.IsAuthenticated != true) return;   // [PermissionAccess] / the global rule answers 401
        var access = context.HttpContext.RequestServices.GetRequiredService<NavigationAccess>();
        var allowed = await access.AllowsAsync(user.GetRole() ?? string.Empty, page, context.HttpContext.RequestAborted);
        if (allowed != true)
        {
            var code = allowed is null ? ErrorCodes.ServiceUnavailable : ErrorCodes.Forbidden;
            context.Result = new ObjectResult(ApiResponse.Fail(code)) { StatusCode = ErrorCodes.StatusFor(code) };
        }
    }
}
