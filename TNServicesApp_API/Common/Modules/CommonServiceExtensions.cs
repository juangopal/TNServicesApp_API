using System.IO.Compression;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using TNServicesApp_API.Common.Auth;
using TNServicesApp_API.Common.Configuration;
using TNServicesApp_API.Common.Data;
using TNServicesApp_API.Common.Mail;
using TNServicesApp_API.Common.Realtime;
using TNServicesApp_API.Common.Security;
using TNServicesApp_API.Common.Storage;

namespace TNServicesApp_API.Common.Modules;

/// <summary>A business domain (education, sports, …) plugs itself in through this.</summary>
public interface IDomainModule
{
    string Code { get; }
    void Register(IServiceCollection services, IConfiguration configuration);
}

public static class CommonServiceExtensions
{
    /// <summary>Everything shared by all domains (code is shared; every domain keeps its own database).</summary>
    public static IServiceCollection AddCommonServices(this IServiceCollection services, IConfiguration config, IWebHostEnvironment env)
    {
        services.AddOptions<JwtOptions>().Bind(config.GetSection(JwtOptions.Section)).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<AuthOptions>().Bind(config.GetSection(AuthOptions.Section)).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<RateLimitOptions>().Bind(config.GetSection(RateLimitOptions.Section)).ValidateDataAnnotations();
        services.AddOptions<EmailOptions>().Bind(config.GetSection(EmailOptions.Section)).ValidateDataAnnotations();
        services.AddOptions<BrevoOptions>().Bind(config.GetSection(BrevoOptions.Section));
        services.AddOptions<ZohoWorkDriveOptions>().Bind(config.GetSection(ZohoWorkDriveOptions.Section));

        services.AddMemoryCache(o => o.SizeLimit = 200_000);   // bounded: every entry declares Size = 1
        services.AddSingleton<IDomainRegistry>(new DomainRegistry(config));   // validated now → bad config fails at start-up
        services.AddSingleton<IDataAccess, SqlDataAccess>();  // stateless, thread-safe
        services.AddSingleton<IPasswordHasher<object>, PasswordHasher<object>>();

        services.AddAppSecurity(config, env);
        services.AddExceptionHandler<GlobalExceptionHandler>();
        services.AddProblemDetails();

        services.AddControllers(o =>
        {
            o.Filters.Add<CsrfValidationFilter>();   // CSRF check on every POST/PUT/PATCH/DELETE
        });

        // Auth (staff + sessions live in each domain's own DB)
        services.AddSingleton<IStaffAuthStore, StaffAuthStore>();
        services.AddSingleton<LoginThrottle>();
        services.AddScoped<IAuthService, AuthService>();

        // Real-time
        services.AddSignalR(o =>
        {
            o.MaximumReceiveMessageSize = 4 * 1024;          // clients don't send data to the hub
            o.EnableDetailedErrors = env.IsDevelopment();
        });
        services.AddSingleton<IRealtimeNotifier, RealtimeNotifier>();

        // Mail (Brevo) — in-memory bounded queue + one background sender
        services.AddSingleton<EmailQueue>();
        services.AddSingleton<IEmailQueue>(sp => sp.GetRequiredService<EmailQueue>());
        services.AddHttpClient<IEmailSender, BrevoEmailSender>((sp, http) =>
        {
            http.BaseAddress = new Uri(sp.GetRequiredService<IOptions<BrevoOptions>>().Value.BaseUrl);
            http.Timeout = TimeSpan.FromSeconds(20);
        });
        services.AddHostedService<EmailDispatcherWorker>();

        // Storage provider (Zoho WorkDrive) — ready to use; endpoints come with the first feature that stores files
        services.AddHttpClient(ZohoTokenProvider.HttpClientName, http => http.Timeout = TimeSpan.FromSeconds(15));
        services.AddSingleton<ZohoTokenProvider>();
        services.AddHttpClient<IFileStorageProvider, ZohoWorkDriveProvider>(http => http.Timeout = TimeSpan.FromSeconds(100));

        services.AddResponseCompression(o =>
        {
            o.EnableForHttps = true;   // bodies contain no secrets (tokens live in cookies), so BREACH doesn't apply
            o.Providers.Add<BrotliCompressionProvider>();
            o.Providers.Add<GzipCompressionProvider>();
            o.MimeTypes = ["application/json"];
        });
        services.Configure<BrotliCompressionProviderOptions>(o => o.Level = CompressionLevel.Fastest);
        services.Configure<GzipCompressionProviderOptions>(o => o.Level = CompressionLevel.Fastest);

        services.AddHealthChecks().AddCheck<DomainDatabasesHealthCheck>("domain-dbs");

        return services;
    }

    public static IServiceCollection AddDomainModules(this IServiceCollection services, IConfiguration config, params IDomainModule[] modules)
    {
        foreach (var m in modules) m.Register(services, config);
        return services;
    }
}

/// <summary>Every enabled domain's database must be reachable. Healthy/Unhealthy only — no names, versions or errors exposed.</summary>
public sealed class DomainDatabasesHealthCheck(IDomainRegistry domains) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        try
        {
            await Task.WhenAll(domains.EnabledCodes.Select(async code =>
            {
                await using var c = new SqlConnection(domains.ConnectionString(code));
                await c.OpenAsync(ct);
            }));
            return HealthCheckResult.Healthy();
        }
        catch
        {
            return HealthCheckResult.Unhealthy();
        }
    }
}
