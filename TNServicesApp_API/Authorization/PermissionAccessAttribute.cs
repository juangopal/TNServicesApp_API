using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using System.Security.Claims;

namespace TNServicesApp_API.Authorization
{
    /// <summary>
    /// Requires the authenticated user to be in at least one of the listed roles.
    /// Combine with [Authorize] on the controller — or use alone and it enforces both.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
    public sealed class PermissionAccessAttribute : Attribute, IAuthorizationFilter
    {
        private readonly string[] _allowedRoles;

        public PermissionAccessAttribute(params string[] allowedRoles)
        {
            _allowedRoles = allowedRoles ?? Array.Empty<string>();
        }

        public void OnAuthorization(AuthorizationFilterContext context)
        {
            var user = context.HttpContext.User;

            // 1. Must be authenticated (JWT present and valid)
            if (user?.Identity?.IsAuthenticated != true)
            {
                context.Result = new UnauthorizedObjectResult(new
                {
                    message = "Authentication required."
                });
                return;
            }

            // 2. If no roles were specified, authentication is enough
            if (_allowedRoles.Length == 0) return;

            // 3. Collect all role claims from the JWT
            var userRoles = user.Claims
                .Where(c => c.Type == ClaimTypes.Role || c.Type == "role")
                .Select(c => c.Value)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            // 4. Require at least one match
            if (!_allowedRoles.Any(r => userRoles.Contains(r)))
            {
                context.Result = new ObjectResult(new
                {
                    message = "You do not have permission to access this resource."
                })
                {
                    StatusCode = StatusCodes.Status403Forbidden
                };
            }
        }
    }
}