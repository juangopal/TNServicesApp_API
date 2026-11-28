using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using TNServicesApp_API.Common.Http;

namespace TNServicesApp_API.Common.Security;

/// <summary>
/// Requires an authenticated user in at least one of the listed roles.
/// The most specific attribute (action over controller) wins, so an action
/// can widen or narrow the controller's rule.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class PermissionAccessAttribute(params string[] allowedRoles) : Attribute, IAuthorizationFilter
{
    private readonly HashSet<string> _roles = new(allowedRoles, StringComparer.OrdinalIgnoreCase);

    public void OnAuthorization(AuthorizationFilterContext context)
    {
        // Only the attribute closest to the action applies
        var nearest = context.ActionDescriptor.FilterDescriptors
            .Where(f => f.Filter is PermissionAccessAttribute)
            .MaxBy(f => f.Scope)?.Filter;
        if (!ReferenceEquals(nearest, this)) return;

        var user = context.HttpContext.User;
        if (user.Identity?.IsAuthenticated != true)
        {
            context.Result = Deny(ErrorCodes.AuthRequired);
            return;
        }

        if (_roles.Count > 0 && !_roles.Contains(user.GetRole() ?? string.Empty))
            context.Result = Deny(ErrorCodes.Forbidden);
    }

    internal static ObjectResult Deny(string code) =>
        new(ApiResponse.Fail(code)) { StatusCode = ErrorCodes.StatusFor(code) };
}

/// <summary>
/// Locks a controller to ONE logical domain: a user signed in to "education"
/// can never call sports/medicine endpoints (and vice versa).
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class DomainAccessAttribute(string domain) : Attribute, IAuthorizationFilter
{
    public string Domain { get; } = domain;

    public void OnAuthorization(AuthorizationFilterContext context)
    {
        var user = context.HttpContext.User;
        if (user.Identity?.IsAuthenticated != true)
        {
            context.Result = PermissionAccessAttribute.Deny(ErrorCodes.AuthRequired);
            return;
        }

        if (!string.Equals(user.GetDomain(), Domain, StringComparison.Ordinal))
            context.Result = PermissionAccessAttribute.Deny(ErrorCodes.DomainForbidden);
    }
}
