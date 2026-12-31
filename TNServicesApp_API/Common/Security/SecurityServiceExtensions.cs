using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using TNServicesApp_API.Common.Auth;
using TNServicesApp_API.Common.Configuration;
using TNServicesApp_API.Common.Http;

namespace TNServicesApp_API.Common.Security;

public static class RateLimitPolicies
{
    public const string Login = "login";
    public const string Upload = "upload";
}

public static class SecurityServiceExtensions
{
    private const string AuthFailureCodeKey = "auth.failure.code";
    private const string CorsPolicy = "Frontend";

    public static IServiceCollection AddAppSecurity(this IServiceCollection services, IConfiguration config, IWebHostEnvironment env)
    {
        // ── Fail fast on unsafe configuration ──
        var jwt = config.GetSection(JwtOptions.Section).Get<JwtOptions>() ?? new JwtOptions();
        if (string.IsNullOrWhiteSpace(jwt.Key) || jwt.Key.Length < 32)
            throw new InvalidOperationException("Jwt:Key is missing or shorter than 32 characters. Set it with `dotnet user-secrets set \"Jwt:Key\" \"<64+ random chars>\"`.");
        if (!env.IsDevelopment() && jwt.Key.StartsWith("DEV_ONLY", StringComparison.Ordinal))
            throw new InvalidOperationException("Refusing to start: the development JWT key cannot be used outside Development.");
        if (jwt.WarningBeforeExpiryMinutes >= jwt.ExpiryMinutes)
            throw new InvalidOperationException("Jwt:WarningBeforeExpiryMinutes must be less than Jwt:ExpiryMinutes.");

        services.AddSingleton<IJwtTokenService, JwtTokenService>();
        services.AddSingleton<ISessionValidator, SessionValidator>();

        // ── Authentication: JWT read from the HttpOnly cookie, session checked on every request ──
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IJwtTokenService>((o, tokens) =>
            {
                o.MapInboundClaims = false;
                o.TokenValidationParameters = tokens.ValidationParameters;
                o.Events = new JwtBearerEvents
                {
                    OnMessageReceived = ctx =>
                    {
                        // header tokens are ignored. [20-12-2026] one cookie per account: the tab's key names its own (AuthCookies)
                        ctx.Token = AuthCookies.GetAuth(ctx.Request);
                        return Task.CompletedTask;
                    },
                    OnTokenValidated = async ctx =>
                    {
                        // [20-12-2026] a sign-in belongs to one tab (TabKey). The cookie was found by this tab's key, so the key
                        // matches; checked again in constant time anyway (costs no database read). A tab without a key or
                        // without its cookie never gets here: no token = 401 AUTH_REQUIRED.
                        if (ctx.Principal is null || !TabKey.Matches(ctx.Principal, TabKey.From(ctx.Request)))
                        {
                            Fail(ctx, ErrorCodes.SessionInvalid);
                            return;
                        }

                        var sid = ctx.Principal?.GetSessionId();
                        var domain = ctx.Principal?.GetDomain();
                        if (sid is null || domain is null || ctx.Principal?.GetUserId() is null) { Fail(ctx, ErrorCodes.SessionInvalid); return; }

                        var validator = ctx.HttpContext.RequestServices.GetRequiredService<ISessionValidator>();
                        var check = await validator.CheckAsync(domain, sid.Value, ctx.HttpContext.RequestAborted);
                        if (!check.IsActive) Fail(ctx, check.Code);
                    },
                    OnAuthenticationFailed = ctx =>
                    {
                        if (!ctx.HttpContext.Items.ContainsKey(AuthFailureCodeKey))
                            ctx.HttpContext.Items[AuthFailureCodeKey] = ctx.Exception is SecurityTokenExpiredException
                                ? ErrorCodes.SessionExpired : ErrorCodes.SessionInvalid;
                        return Task.CompletedTask;
                    },
                    OnChallenge = async ctx =>
                    {
                        ctx.HandleResponse();
                        var code = ctx.HttpContext.Items[AuthFailureCodeKey] as string ?? ErrorCodes.AuthRequired;
                        // [16-12-2026] session couldn't be checked (DB down) → 503, request still refused. The cookie is kept
                        // because the app's logout needs it to end the session row once the DB is back.
                        var unavailable = code == ErrorCodes.ServiceUnavailable;
                        // dead token: remove it. [20-12-2026] only THIS tab's cookie; the browser's other accounts keep theirs
                        if (code != ErrorCodes.AuthRequired && !unavailable) AuthCookies.ClearAuth(ctx.HttpContext);
                        ctx.Response.StatusCode = unavailable ? StatusCodes.Status503ServiceUnavailable : StatusCodes.Status401Unauthorized;
                        await ctx.Response.WriteAsJsonAsync(ApiResponse.Fail(code));
                    },
                    OnForbidden = async ctx =>
                    {
                        ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                        await ctx.Response.WriteAsJsonAsync(ApiResponse.Fail(ErrorCodes.Forbidden));
                    }
                };
            });

        services.AddAuthorization();

        // ── CSRF ── [20-12-2026] no antiforgery cookie any more: one shared cookie can't belong to several people signed in
        // in one browser. Every change needs this tab's secret key in the X-Tab-Key header (TabKey.From takes no ?tk= for
        // POST / PUT / DELETE), which another website can neither read nor send (CORS + SameSite=Strict cookies).

        // ── CORS: only the configured front-end origins, with cookies ──
        var origins = config.GetSection("AllowedOrigins").Get<string[]>() ?? [];
        services.AddCors(o => o.AddPolicy(CorsPolicy, p => p
            .WithOrigins(origins)
            .WithMethods("GET", "POST", "PUT", "DELETE")
            .WithHeaders("Content-Type", "X-Requested-With", "X-SignalR-User-Agent", TabKey.Header)   // [20-12-2026] + tab key, - CSRF header
            .AllowCredentials()
            .SetPreflightMaxAge(TimeSpan.FromHours(1))));

        // ── Rate limiting: per signed-in user, else per IP (one abuser can't block everyone) ──
        var rl = config.GetSection(RateLimitOptions.Section).Get<RateLimitOptions>() ?? new RateLimitOptions();
        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.OnRejected = async (ctx, ct) =>
            {
                if (ctx.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retry))
                    ctx.HttpContext.Response.Headers.RetryAfter = ((int)retry.TotalSeconds).ToString();
                await ctx.HttpContext.Response.WriteAsJsonAsync(ApiResponse.Fail(ErrorCodes.RateLimited), ct);
            };

            o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
                RateLimitPartition.GetFixedWindowLimiter(PartitionKey(ctx), _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = rl.PermitPerMinute,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0
                }));

            // [16-12-2026] "Stay signed in" counts per person (was per address: an office behind one address shared its 10 tries)
            o.AddPolicy(RateLimitPolicies.Login, ctx =>
                RateLimitPartition.GetSlidingWindowLimiter(PartitionKey(ctx), _ => new SlidingWindowRateLimiterOptions
                {
                    PermitLimit = rl.LoginPermitPerMinute,
                    Window = TimeSpan.FromMinutes(1),
                    SegmentsPerWindow = 4,
                    QueueLimit = 0
                }));

            o.AddPolicy(RateLimitPolicies.Upload, ctx =>
                RateLimitPartition.GetFixedWindowLimiter(PartitionKey(ctx), _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = rl.UploadPermitPerMinute,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0
                }));
        });

        // ── Model validation errors → standard envelope (field names + messages only).
        //    PostConfigure: must run AFTER AddControllers' own defaults, which would overwrite it. ──
        services.PostConfigure<ApiBehaviorOptions>(o => o.InvalidModelStateResponseFactory = ctx =>
        {
            // [16-12-2026] a body over the size limit can't be read, so MVC only sees "invalid form" → say what is really wrong
            var request = ctx.HttpContext.Request;
            if (request.ContentLength > ctx.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>()?.MaxRequestBodySize)
                return PermissionAccessAttribute.Deny(ErrorCodes.PayloadTooLarge);

            // [16-12-2026] for an unreadable body MVC adds "The request field is required": computer talk about our parameter name
            var body = ctx.ActionDescriptor.Parameters.FirstOrDefault(p => p.BindingInfo?.BindingSource == BindingSource.Body)?.Name;
            var errors = ctx.ModelState
                .Where(kv => kv.Value?.Errors.Count > 0 && kv.Key != body)
                .ToDictionary(
                    kv => JsonName(kv.Key),
                    kv => kv.Value!.Errors.Select(e => string.IsNullOrWhiteSpace(e.ErrorMessage) ? "Please check this." : e.ErrorMessage).ToArray());
            return new BadRequestObjectResult(ApiResponse.Fail(ErrorCodes.ValidationFailed, errors: errors));
        });

        // ── Trust X-Forwarded-* only from proxies listed in config (default: loopback only) ──
        services.Configure<ForwardedHeadersOptions>(o =>
        {
            o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            o.ForwardLimit = 1;
            foreach (var proxy in config.GetSection("KnownProxies").Get<string[]>() ?? [])
                if (System.Net.IPAddress.TryParse(proxy, out var ip)) o.KnownProxies.Add(ip);
        });

        if (!env.IsDevelopment())
            services.AddHsts(o => { o.MaxAge = TimeSpan.FromDays(365); o.IncludeSubDomains = true; });

        return services;
    }

    public static WebApplication UseAppSecurity(this WebApplication app)
    {
        app.UseForwardedHeaders();
        app.UseExceptionHandler();
        app.UseStatusCodePages(ctx => StatusCodeEnvelope.WriteAsync(ctx));
        app.UseMiddleware<SecurityHeadersMiddleware>();
        if (!app.Environment.IsDevelopment()) app.UseHsts();
        app.UseHttpsRedirection();
        app.UseCors(CorsPolicy);
        // [16-12-2026] CORS doesn't cover WebSockets, so other websites are refused here (cross-site WebSocket hijacking)
        var webSockets = new WebSocketOptions();
        foreach (var origin in app.Configuration.GetSection("AllowedOrigins").Get<string[]>() ?? []) webSockets.AllowedOrigins.Add(origin);
        app.UseWebSockets(webSockets);
        app.UseAuthentication();
        app.UseRateLimiter();          // after auth → partitions by user id
        app.UseAuthorization();
        return app;
    }

    private static string PartitionKey(HttpContext ctx) =>
        ctx.User.GetUserId() is { } uid ? "u:" + ctx.User.GetDomain() + ":" + uid : "ip:" + ClientInfo.GetNetwork(ctx);

    private static void Fail(TokenValidatedContext ctx, string code)
    {
        ctx.HttpContext.Items[AuthFailureCodeKey] = code;
        ctx.Fail(code);
    }

    private static string JsonName(string key)
    {
        var k = key.Replace("$.", "", StringComparison.Ordinal).TrimStart('$', '.');
        return k.Length == 0 ? "body" : char.ToLowerInvariant(k[0]) + k[1..];
    }
}
