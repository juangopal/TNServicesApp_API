using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.IdentityModel.Tokens;
using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using TNServicesApp_API.DataAccess;
using TNServicesApp_API.Extensions;
using TNServicesApp_API.Repositories.IRepositories;

var builder = WebApplication.CreateBuilder(args);

// ───── 0. Config & key safety checks ─────
var jwtSettingsEarly = builder.Configuration.GetSection("Jwt");
var signingKey = jwtSettingsEarly["Key"];

if (string.IsNullOrWhiteSpace(signingKey) || signingKey.Length < 32)
    throw new InvalidOperationException(
        "Jwt:Key is missing or shorter than 32 characters. " +
        "Set it in appsettings.Development.json (dev) or via the Jwt__Key env var (prod).");

// ⚠️ Hard-block the placeholder key in Production
if (builder.Environment.IsProduction() &&
    signingKey.StartsWith("THIS_IS_A_VERY_LONG_SECRET"))
{
    throw new InvalidOperationException(
        "Refusing to start: you are running in Production with the placeholder Jwt:Key. " +
        "Set Jwt__Key via environment variables or a secret manager.");
}

var expiryMinutes = jwtSettingsEarly.GetValue<double?>("ExpiryMinutes") ?? 60;
var warningMinutes = jwtSettingsEarly.GetValue<double?>("WarningBeforeExpiryMinutes") ?? 2;

if (warningMinutes >= expiryMinutes)
    throw new InvalidOperationException(
        "Jwt:WarningBeforeExpiryMinutes must be less than Jwt:ExpiryMinutes.");


// ───── 1. JWT Authentication ─────
var jwtSettings = builder.Configuration.GetSection("Jwt");
var jwtKey = Encoding.ASCII.GetBytes(jwtSettings["Key"]!);

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = jwtSettings["Issuer"],
            ValidAudience = jwtSettings["Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(jwtKey),
            ClockSkew = TimeSpan.Zero,
            // ✅ Ensure role claims are correctly mapped from JWT → ClaimsIdentity
            RoleClaimType = ClaimTypes.Role,
            NameClaimType = ClaimTypes.Name
        };

        // Read JWT from the HttpOnly cookie instead of the Authorization header
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                if (context.Request.Cookies.ContainsKey("auth_token"))
                    context.Token = context.Request.Cookies["auth_token"];
                return Task.CompletedTask;
            },

            OnAuthenticationFailed = context =>
            {
                Console.WriteLine($"[AUTH-FAILED] {context.Exception.GetType().Name}: {context.Exception.Message}");
                return Task.CompletedTask;
            },

            OnTokenValidated = async context =>
            {
                var path = context.HttpContext.Request.Path.Value ?? string.Empty;

                // Refresh rotates the session; logout revokes it. Both manage the row
                // themselves — running IsSessionActive first would block recovery
                // from a just-rotated or just-expired token.
                if (path.EndsWith("/refresh", StringComparison.OrdinalIgnoreCase) ||
                    path.EndsWith("/logout", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                var sidClaim = context.Principal?.FindFirst("sid")?.Value;

                if (string.IsNullOrEmpty(sidClaim) || !Guid.TryParse(sidClaim, out var sessionId))
                {
                    context.Fail("Session ID missing or invalid.");
                    return;
                }

                var authRepo = context.HttpContext.RequestServices
                    .GetRequiredService<IAuthRepository>();

                if (!await authRepo.IsSessionActiveRepo(sessionId))
                {
                    context.Fail("Session is no longer active.");
                }
            }
        };
    });

builder.Services.AddAuthorization();

// ───── 2. CORS ─────
// ✅ Bug 1 fix — origins are now driven entirely by configuration.
// appsettings.Development.json adds localhost:5173; appsettings.json has prod only.
var allowedOrigins = builder.Configuration
    .GetSection("AllowedOrigins").Get<string[]>() ?? Array.Empty<string>();

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowFrontend", policy =>
    {
        policy.WithOrigins(allowedOrigins)
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials();
    });
});

// ───── 3. Rate Limiting ─────
var rateLimit = builder.Configuration.GetSection("RateLimiting");
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    // ✅ Bug 5 fix — JSON body + Retry-After so FE gets a parseable message
    options.OnRejected = async (ctx, ct) =>
    {
        ctx.HttpContext.Response.StatusCode = 429;
        ctx.HttpContext.Response.ContentType = "application/json";
        ctx.HttpContext.Response.Headers.RetryAfter =
            rateLimit.GetValue<int>("WindowInSeconds").ToString();

        await ctx.HttpContext.Response.WriteAsJsonAsync(new
        {
            message = "Too many attempts. Please wait a minute and try again."
        }, ct);
    };

    options.AddFixedWindowLimiter("fixed", opt =>
    {
        opt.PermitLimit = rateLimit.GetValue<int>("PermitLimit");
        opt.Window = TimeSpan.FromSeconds(rateLimit.GetValue<int>("WindowInSeconds"));
        opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
        opt.QueueLimit = 0;
    });

    options.AddFixedWindowLimiter("login", opt =>
    {
        opt.PermitLimit = rateLimit.GetValue<int>("LoginPermitLimit");
        opt.Window = TimeSpan.FromSeconds(rateLimit.GetValue<int>("LoginWindowSeconds"));
        opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
        opt.QueueLimit = 0;
    });
});

// ───── 4. Antiforgery (CSRF) ─────
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-XSRF-TOKEN";   // matches FE axios header
    options.Cookie.HttpOnly = false;        // must be readable by FE getCookie()
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.Name = "XSRF-TOKEN";
});

// ───── 5. App services ─────
builder.Services.AddControllers();
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<IPasswordHasher<object>, PasswordHasher<object>>();
builder.Services.AddScoped<IDataAccess, SqlDataAccess>();
builder.Services.AddRepositories();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

// ───── 6. Pipeline — ORDER IS CRITICAL ─────

// ✅ Bug 3 fix — turn AntiforgeryValidationException into a JSON 400
// so FE getErrorMessage shows a real cause instead of "HTTP error: 400".
app.UseExceptionHandler(handler =>
{
    handler.Run(async ctx =>
    {
        var feature = ctx.Features.Get<IExceptionHandlerFeature>();

        if (feature?.Error is AntiforgeryValidationException)
        {
            ctx.Response.StatusCode = 400;
            ctx.Response.ContentType = "application/json";
            await ctx.Response.WriteAsJsonAsync(new
            {
                message = "Invalid or missing CSRF token. Please log in again."
            });
            return;
        }

        ctx.Response.StatusCode = 500;
        ctx.Response.ContentType = "application/json";
        await ctx.Response.WriteAsJsonAsync(new
        {
            message = "An unexpected error occurred."
        });
    });
});

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseForwardedHeaders(new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
});

app.UseHttpsRedirection();
app.UseCors("AllowFrontend");
app.UseRateLimiter();
app.UseAuthentication();

app.Use(async (context, next) =>
{
    Console.WriteLine($"[PIPELINE] {context.Request.Method} {context.Request.Path}");
    Console.WriteLine($"[PIPELINE] cookie present: {context.Request.Cookies.ContainsKey("auth_token")}");
    await next();
    Console.WriteLine($"[PIPELINE] response status: {context.Response.StatusCode}");
});
app.UseAuthorization();
app.UseAntiforgery();

app.MapControllers().RequireRateLimiting("fixed");

app.Run();