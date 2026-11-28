using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using TNServicesApp_API.Common.Http;

namespace TNServicesApp_API.Common.Security;

/// <summary>
/// Global CSRF check for every state-changing request (POST/PUT/PATCH/DELETE).
/// Lightweight replacement for MVC's AutoValidateAntiforgeryToken (which needs
/// the Razor view stack). Opt out per action with [IgnoreAntiforgeryToken].
/// </summary>
public sealed class CsrfValidationFilter(IAntiforgery antiforgery) : IAsyncAuthorizationFilter, IOrderedFilter
{
    public int Order => 1000;   // after authentication/authorization filters

    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var method = context.HttpContext.Request.Method;
        if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method) || HttpMethods.IsTrace(method))
            return;

        if (context.Result is not null) return;   // already rejected by an earlier filter
        if (context.Filters.OfType<IgnoreAntiforgeryTokenAttribute>().Any()) return;

        try
        {
            await antiforgery.ValidateRequestAsync(context.HttpContext);
        }
        catch (AntiforgeryValidationException)
        {
            context.Result = new ObjectResult(ApiResponse.Fail(ErrorCodes.CsrfInvalid)) { StatusCode = ErrorCodes.StatusFor(ErrorCodes.CsrfInvalid) };
        }
    }
}
