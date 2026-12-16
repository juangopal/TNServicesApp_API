using System.IO.Compression;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Caching.Memory;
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
        services.AddOptions<RateLimitOptions>().Bind(config.GetSection(RateLimitOptions.Section)).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<EmailOptions>().Bind(config.GetSection(EmailOptions.Section)).ValidateDataAnnotations().ValidateOnStart();
        // [16-12-2026] checked at start-up; the test inbox must never receive real people's mail
        services.AddOptions<BrevoOptions>().Bind(config.GetSection(BrevoOptions.Section)).ValidateDataAnnotations()
            .Validate(o => o.TestRecipient is null || env.IsDevelopment(), "Brevo:TestRecipient is allowed in Development only.")
            .ValidateOnStart();
        services.AddOptions<StratusOptions>().Bind(config.GetSection(StratusOptions.Section)).ValidateDataAnnotations().ValidateOnStart();   // [16-12-2026]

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
            o.ModelBindingMessageProvider.SetMissingRequestBodyRequiredValueAccessor(() => "Please fill in the form.");
        })
        // [16-12-2026] false: a wrong value is answered with a plain sentence, not with "could not be converted to System.DateOnly, LineNumber: 0"
        .AddJsonOptions(o => o.AllowInputFormatterExceptionMessages = false);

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
        services.AddSingleton<LiveConnections>();   // [16-12-2026] who is connected right now
        services.AddSingleton<IRealtimeNotifier, RealtimeNotifier>();

        // Mail (Brevo) — in-memory bounded queue + one background sender
        services.AddSingleton<EmailQueue>();
        services.AddSingleton<IEmailQueue>(sp => sp.GetRequiredService<EmailQueue>());
        services.AddHttpClient<IEmailSender, BrevoEmailSender>((sp, http) =>
        {
            http.BaseAddress = new Uri(sp.GetRequiredService<IOptions<BrevoOptions>>().Value.BaseUrl);
            http.Timeout = TimeSpan.FromSeconds(20);
        });
        services.AddSingleton<MailMonitor>();   // [16-12-2026] mail connection + result of the last mail (app + log)
        services.AddHostedService<EmailDispatcherWorker>();

        // [16-12-2026] Files (Zoho Stratus)
        services.AddHttpClient(ZohoTokenProvider.HttpClientName, http => http.Timeout = TimeSpan.FromSeconds(15));
        services.AddSingleton<ZohoTokenProvider>();
        services.AddHttpClient<IFileStorage, StratusStorage>(http => http.Timeout = TimeSpan.FromSeconds(100));
        services.AddSingleton<StorageUsage>();     // keeps us inside the free limits
        services.AddSingleton<StorageMonitor>();   // storage connection (app + log), checked at start-up
        services.AddHostedService(sp => sp.GetRequiredService<StorageMonitor>());

        services.AddResponseCompression(o =>
        {
            o.EnableForHttps = true;   // bodies contain no secrets (tokens live in cookies), so BREACH doesn't apply
            o.Providers.Add<BrotliCompressionProvider>();
            o.Providers.Add<GzipCompressionProvider>();
            o.MimeTypes = ["application/json"];
        });
        services.Configure<BrotliCompressionProviderOptions>(o => o.Level = CompressionLevel.Fastest);
        services.Configure<GzipCompressionProviderOptions>(o => o.Level = CompressionLevel.Fastest);

        // [16-12-2026] 3 s limit: a frozen database must count as down quickly (the front end signs users out on it)
        services.AddHealthChecks().AddCheck<DomainDatabasesHealthCheck>("domain-dbs", timeout: TimeSpan.FromSeconds(3));

        return services;
    }

    public static IServiceCollection AddDomainModules(this IServiceCollection services, IConfiguration config, params IDomainModule[] modules)
    {
        foreach (var m in modules) m.Register(services, config);
        return services;
    }
}

/// <summary>
/// Every enabled domain's database must be reachable. Healthy/Unhealthy only — no names, versions or errors exposed.
/// [16-12-2026] /health is open to everybody, so all callers within one second share one check: it can't be used to flood the database.
/// </summary>
public sealed class DomainDatabasesHealthCheck(IDomainRegistry domains, IMemoryCache cache) : IHealthCheck
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(3);

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        var answer = cache.GetOrCreate("health", entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(1);
            entry.Size = 1;
            return DatabasesAnswerAsync();   // not awaited: callers that come now wait for this same check
        })!;
        return await answer.WaitAsync(ct) ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy();
    }

    private async Task<bool> DatabasesAnswerAsync()
    {
        using var timer = new CancellationTokenSource(Limit);
        try
        {
            await Task.WhenAll(domains.EnabledCodes.Select(async code =>
            {
                await using var c = new SqlConnection(domains.ConnectionString(code));
                await c.OpenAsync(timer.Token);
                // [16-12-2026] a pooled connection can open without reaching SQL Server → prove that it answers
                await using var cmd = new SqlCommand("SELECT 1", c) { CommandTimeout = Limit.Seconds };
                await cmd.ExecuteScalarAsync(timer.Token);
            }));
            return true;
        }
        catch
        {
            return false;
        }
    }
}
