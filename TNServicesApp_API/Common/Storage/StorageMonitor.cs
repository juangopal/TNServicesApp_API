using Microsoft.Extensions.Options;
using TNServicesApp_API.Common.Configuration;
using TNServicesApp_API.Common.Http;

namespace TNServicesApp_API.Common.Storage;

/// <param name="Action">"upload", "download" or "delete".</param>
/// <param name="Problem">null = it worked.</param>
public sealed record LastFileAction(string Action, DateTime At, string? Problem);

/// <summary>[16-12-2026] What the app may show. Bucket name and amounts used stay on the server: they are in the API log only.</summary>
/// <param name="State">"checking", "connected", "problem" or "off".</param>
public sealed record StorageStatus(string State, string? Problem, LastFileAction? Last);

/// <summary>
/// [16-12-2026] Can we use the bucket? Shown in the app and in the API log ("Storage CONNECTED / NOT CONNECTED").
/// Checked in the background, one check at a time: at start-up, after a failure and when somebody looks. A check is free.
/// </summary>
public sealed class StorageMonitor(IServiceScopeFactory scopes, StorageUsage usage, IOptions<StratusOptions> options, ILogger<StorageMonitor> logger)
    : IHostedService
{
    private static readonly TimeSpan FreshFor = TimeSpan.FromSeconds(30);

    private sealed record Connection(string State, string? Problem = null);

    private readonly StratusOptions _o = options.Value;
    private Connection _connection = new(options.Value.IsConfigured ? "checking" : "off");
    private LastFileAction? _last;
    private DateTime _checkedAt;
    private int _checking;   // 1 = a check is running

    public Task StartAsync(CancellationToken ct)
    {
        if (_o.IsConfigured) CheckInBackground();
        else logger.LogWarning("Storage is OFF: run Docs/Set-StratusKey.ps1 and set Stratus:BucketUrl and Stratus:ProjectId");
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;

    /// <summary>Answers at once with what is known; refreshes in the background when that is old.</summary>
    public StorageStatus Current()
    {
        if (DateTime.UtcNow - _checkedAt > FreshFor) CheckInBackground();
        var (state, problem) = _connection;
        return new(state, problem, _last);
    }

    public void Finished(string action, StorageException? error = null)
    {
        _last = new(action, DateTime.UtcNow, error?.Message);
        if (error?.Code == ErrorCodes.StorageUnavailable) CheckInBackground();   // only this file, or the whole connection?
    }

    private void CheckInBackground()
    {
        if (!_o.IsConfigured || Interlocked.Exchange(ref _checking, 1) == 1) return;
        _ = Task.Run(async () =>
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<IFileStorage>().CheckConnectionAsync(CancellationToken.None);
                Set(new("connected"));
            }
            catch (StorageException ex) { Set(new("problem", ex.Message)); }
            catch (Exception ex)
            {
                logger.LogError(ex, "Storage status check failed");
                Set(new("problem", "The storage check failed. See the API log."));
            }
            finally
            {
                _checkedAt = DateTime.UtcNow;
                Volatile.Write(ref _checking, 0);
            }
        });
    }

    /// <summary>Logs only when something changed.</summary>
    private void Set(Connection now)
    {
        if (now == _connection) return;
        _connection = now;
        if (now.Problem is not null)
        {
            logger.LogWarning("Storage NOT CONNECTED: {Problem}", now.Problem);
            return;
        }

        var used = usage.Current();
        logger.LogInformation("Storage CONNECTED: {Bucket}. Used: {Mb:0.0} of {MaxMb} MB; last 31 days: {Up} of {MaxUp} uploads, {Down} of {MaxDown} downloads",
            _o.BucketHost, used.StoredBytes / 1048576d, _o.StoredMbLimit, used.Uploads, _o.UploadLimit, used.Downloads, _o.DownloadLimit);
    }
}
