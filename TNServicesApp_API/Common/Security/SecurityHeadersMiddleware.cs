namespace TNServicesApp_API.Common.Security;

/// <summary>
/// Hardening headers for every API response. The API only serves JSON,
/// so the policy is maximally strict (nothing may render, frame or execute).
/// </summary>
public sealed class SecurityHeadersMiddleware(RequestDelegate next, IWebHostEnvironment env)
{
    private readonly bool _isDev = env.IsDevelopment();

    public Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path;
        var isSwagger = _isDev && path.StartsWithSegments("/swagger");

        context.Response.OnStarting(static state =>
        {
            var (ctx, swagger) = ((HttpContext, bool))state;
            var h = ctx.Response.Headers;
            h.XContentTypeOptions = "nosniff";
            h.XFrameOptions = "DENY";
            h["Referrer-Policy"] = "no-referrer";
            h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=()";
            h["Cross-Origin-Opener-Policy"] = "same-origin";
            h["Cross-Origin-Resource-Policy"] = "same-site";
            h["X-Permitted-Cross-Domain-Policies"] = "none";

            if (!swagger)
            {
                h.ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'; base-uri 'none'";
                // Sensitive data must never be stored by browsers or proxies
                if (!h.ContainsKey("Cache-Control"))
                {
                    h.CacheControl = "no-store";
                    h.Pragma = "no-cache";
                }
            }

            h.Remove("X-Powered-By");
            return Task.CompletedTask;
        }, (context, isSwagger));

        return next(context);
    }
}
