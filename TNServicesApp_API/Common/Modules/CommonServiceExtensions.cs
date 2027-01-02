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
        // [17-12-2026] the server key for encrypted mail (and later Aadhaar numbers): the API refuses to start without it
        services.AddOptions<CryptoOptions>().Bind(config.GetSection(CryptoOptions.Section))
            .Validate(o => o.IsValid, "Crypto:DataKey is missing or not 32 bytes in base64. Set it with: dotnet user-secrets set \"Crypto:DataKey\" \"<base64 of 32 random bytes>\"")
            .ValidateOnStart();
        services.AddSingleton<DataCrypto>();

        services.AddMemoryCache(o => o.SizeLimit = 200_000);   // bounded: every entry declares Size = 1
        var registry = new DomainRegistry(config);   // [02-01-2027] also names the health checks below
        services.AddSingleton<IDomainRegistry>(registry);   // validated now → bad config fails at start-up
        services.AddSingleton<IDataAccess, SqlDataAccess>();  // stateless, thread-safe
        services.AddSingleton<IPasswordHasher<object>, PasswordHasher<object>>();

        services.AddAppSecurity(config, env);
        services.AddExceptionHandler<GlobalExceptionHandler>();
        services.AddProblemDetails();

        services.AddControllers(o =>
        {
            // [20-12-2026] CsrfValidationFilter removed: every change needs the tab key header instead (TabKey.cs)
            o.ModelBindingMessageProvider.SetMissingRequestBodyRequiredValueAccessor(() => "Please fill in the form.");
        })
        // [16-12-2026] false: a wrong value is answered with a plain sentence, not with "could not be converted to System.DateOnly, LineNumber: 0"
        .AddJsonOptions(o => o.AllowInputFormatterExceptionMessages = false);

        // Auth (people + sessions live in each domain's own DB). [17-12-2026] AuthStore (TNS_SP_Auth) replaced StaffAuthStore (TNS_006/007)
        services.AddSingleton<AuthStore>();
        services.AddSingleton<LoginThrottle>();
        services.AddScoped<IAuthService, AuthService>();

        // Real-time
        services.AddSignalR(o =>
        {
            o.MaximumReceiveMessageSize = 4 * 1024;          // clients don't send data to the hub
            o.EnableDetailedErrors = env.IsDevelopment();
        });
        services.AddSingleton<LiveConnections>();   // [16-12-2026] who is connected right now
        // [18-12-2026] online periods (TNS_SP_Connections) + live push to the User management page; also closes left-open periods at start-up,
        // cleans the history every night and closes open periods at stop
        services.AddSingleton<PresenceTracker>();
        services.AddHostedService(sp => sp.GetRequiredService<PresenceTracker>());
        services.AddSingleton<IRealtimeNotifier, RealtimeNotifier>();

        // Mail (Brevo). [17-12-2026] Was an in-memory queue (lost on restart): now every mail waits encrypted in the domain
        // database's dbo.MailOutbox and one background sender delivers it
        services.AddSingleton<MailOutbox>();
        services.AddSingleton<MailHeadings>();   // [27-12-2026] every mail's heading: Government of Tamil Nadu, the domain's service, its title
        services.AddHttpClient<IEmailSender, BrevoEmailSender>((sp, http) =>
        {
            http.BaseAddress = new Uri(sp.GetRequiredService<IOptions<BrevoOptions>>().Value.BaseUrl);
            http.Timeout = TimeSpan.FromSeconds(20);
        });
        services.AddSingleton<MailMonitor>();   // [16-12-2026] mail connection + result of the last mail (app + log)
        services.AddHostedService<MailOutboxWorker>();   // [17-12-2026] was EmailDispatcherWorker

        // [16-12-2026] Files (Zoho Stratus)
        services.AddHttpClient(ZohoTokenProvider.HttpClientName, http => http.Timeout = TimeSpan.FromSeconds(15));
        services.AddSingleton<ZohoTokenProvider>();
        // [20-12-2026] one long-lived pool of connections to Zoho: a request reuses an open, already-encrypted connection
        // (before: the factory renewed the handler every 2 minutes = a new TLS handshake, ~0.2 - 0.5 s, for the next file).
        // Connections still renew every 10 minutes, so a changed Zoho address is picked up. (Zoho speaks HTTP/1.1 only,
        // checked 20-12-2026, so no HTTP/2 settings: the pool opens extra connections when photos load at the same time.)
        services.AddHttpClient<IFileStorage, StratusStorage>(http => http.Timeout = TimeSpan.FromSeconds(100))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                PooledConnectionLifetime = TimeSpan.FromMinutes(10),
                PooledConnectionIdleTimeout = TimeSpan.FromMinutes(5),
                ConnectTimeout = TimeSpan.FromSeconds(10),
            })
            .SetHandlerLifetime(Timeout.InfiniteTimeSpan);
        services.AddSingleton<PhotoStore>();   // [20-12-2026] people's photos: checked, cleaned, kept in memory after the first view
        services.AddSingleton<StorageUsage>();     // keeps us inside the free limits
        services.AddSingleton<StorageMonitor>();   // storage connection (app + log), checked at start-up
        services.AddHostedService(sp => sp.GetRequiredService<StorageMonitor>());
        services.AddSingleton<FileScanner>();   // [01-01-2027] point 3: every upload checked by Microsoft Defender (app + log)
        services.AddHostedService(sp => sp.GetRequiredService<FileScanner>());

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
        // [02-01-2027] one check per switched-on domain, tagged with its code: /health/{domain} asks only that domain's database,
        //              so one domain's database going down signs out only that domain's users
        var checks = services.AddHealthChecks();
        foreach (var code in registry.EnabledCodes)
            checks.Add(new HealthCheckRegistration($"db-{code}",
                sp => new DomainDatabaseHealthCheck(code, sp.GetRequiredService<IDomainRegistry>(), sp.GetRequiredService<IMemoryCache>()),
                HealthStatus.Unhealthy, [code], TimeSpan.FromSeconds(3)));

        return services;
    }

    public static IServiceCollection AddDomainModules(this IServiceCollection services, IConfiguration config, params IDomainModule[] modules)
    {
        foreach (var m in modules) m.Register(services, config);
        return services;
    }
}

/// <summary>
/// One domain's database must be reachable. Healthy/Unhealthy only — no names, versions or errors exposed.
/// [16-12-2026] /health is open to everybody, so all callers within one second share one check: it can't be used to flood the database.
/// [02-01-2027] was one check over every domain's database (DomainDatabasesHealthCheck); now one per domain (/health/{domain}).
/// </summary>
public sealed class DomainDatabaseHealthCheck(string code, IDomainRegistry domains, IMemoryCache cache) : IHealthCheck
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(3);

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        var answer = cache.GetOrCreate("health:" + code, entry =>   // [02-01-2027] one answer a second per domain
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(1);
            entry.Size = 1;
            return DatabaseAnswerAsync();   // not awaited: callers that come now wait for this same check
        })!;
        return await answer.WaitAsync(ct) ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy();
    }

    private async Task<bool> DatabaseAnswerAsync()
    {
        using var timer = new CancellationTokenSource(Limit);
        try
        {
            await using var c = new SqlConnection(domains.ConnectionString(code));   // [02-01-2027] this domain only
            await c.OpenAsync(timer.Token);
            // [16-12-2026] a pooled connection can open without reaching SQL Server → prove that it answers
            await using var cmd = new SqlCommand("SELECT 1", c) { CommandTimeout = Limit.Seconds };
            await cmd.ExecuteScalarAsync(timer.Token);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
