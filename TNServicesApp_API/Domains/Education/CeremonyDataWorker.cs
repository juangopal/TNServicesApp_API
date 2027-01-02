using System.Text.Json;
using System.Threading.Channels;
using TNServicesApp_API.Common.Http;
using TNServicesApp_API.Common.Realtime;
using TNServicesApp_API.Common.Security;
using TNServicesApp_API.Common.Storage;
using TNServicesApp_API.Domains.Education.Repositories;

namespace TNServicesApp_API.Domains.Education;

/// <summary>
/// [02-01-2027] New (change 059, owner point 5). Deletes a closed ceremony's personal data once a Developer / Super Admin has
/// started it (Settings > Ceremonies: the mailed code + the signed approval letter; TNS_SP_CeremonyData purge-start).
///   1. the rows: TNS_SP_CeremonyData purge-step until done. Each step is its own short transaction of at most 500 rows, so nobody else's
///      work waits behind one long lock. Only the ranking stays (dbo.CeremonyResults).
///   2. the stored files (photos, mark sheets, Aadhaar proofs): the database queues their keys (dbo.StorageDeletes); each is
///      removed from storage here. One that can't be removed now is tried again after 15 minutes (at most 20 tries).
/// Wake() = look now. It looks once at start-up too, so a deletion that a restart cut short carries on. No timer runs while
/// nothing waits. When a ceremony is done, every open page hears it ("ceremony") - no page asks the server for the status.
/// </summary>
public sealed class CeremonyDataWorker(IEducationRegistryRepository registry, IFileStorage storage, IRealtimeNotifier realtime,
                                       ILogger<CeremonyDataWorker> logger) : BackgroundService
{
    private const int Batch = 100;                                        // storage keys a round
    private static readonly TimeSpan Retry = TimeSpan.FromMinutes(15);   // something waits: look again after this

    // Capacity 1, extra signals dropped: any number of wake-ups while busy = one more round
    private readonly Channel<bool> _wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    {
        FullMode = BoundedChannelFullMode.DropWrite,
        SingleReader = true
    });

    public void Wake() => _wake.Writer.TryWrite(true);

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            bool waiting;
            try { waiting = await RoundAsync(stop); }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                logger.LogWarning("Deleting a ceremony's personal data paused; it is tried again in 15 minutes: {Problem}", ex.Message);
                waiting = true;
            }

            using var round = CancellationTokenSource.CreateLinkedTokenSource(stop);
            if (waiting) round.CancelAfter(Retry);
            try { await _wake.Reader.ReadAsync(round.Token); }
            catch (OperationCanceledException) when (!stop.IsCancellationRequested) { /* time to try again */ }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>One round. true = something still waits (the database or storage couldn't be reached, or a file stays).</summary>
    private async Task<bool> RoundAsync(CancellationToken stop)
    {
        var running = await registry.CeremonyDataAsync("purge-running", new { }, stop);
        if (!running.IsSuccess) return true;
        foreach (var e in running.Data.EnumerateArray())
        {
            var eventId = e.GetProperty("eventId").GetInt32();
            while (true)
            {
                var step = await registry.CeremonyDataAsync("purge-step", new { eventId }, stop);
                if (!step.IsSuccess) return true;
                if (step.Data.GetProperty("done").GetBoolean()) break;
            }
            logger.LogInformation("The personal data of ceremony {EventId} is deleted; its ranking is kept.", eventId);
            await realtime.ChangedAsync(DomainCodes.Education, new ChangedMessage("ceremony"));   // Settings and Previous ceremonies refresh
        }

        while (true)
        {
            var list = await registry.CeremonyDataAsync("storage-list", new { max = Batch }, stop);
            if (!list.IsSuccess) return true;
            if (list.Data.ValueKind != JsonValueKind.Array || list.Data.GetArrayLength() == 0) return false;
            List<string> done = [], failed = [];
            foreach (var item in list.Data.EnumerateArray())
            {
                var key = item.GetProperty("key").GetString()!;
                var cut = key.LastIndexOf('/') + 1;
                try
                {
                    await storage.DeleteAsync(key[..cut], key[cut..], stop);
                    done.Add(key);
                }
                catch (StorageException ex) when (ex.Code == ErrorCodes.FileNotFound) { done.Add(key); }   // already gone
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    failed.Add(key);
                    logger.LogWarning("A deleted ceremony's file stays in storage for now (tried again later): {Problem}", ex.Message);
                }
            }
            var saved = await registry.CeremonyDataAsync("storage-done", new { done, failed }, stop);
            if (!saved.IsSuccess || failed.Count > 0) return true;
        }
    }
}
