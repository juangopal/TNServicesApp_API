using System.Text.Json;
using Microsoft.Extensions.Options;
using TNServicesApp_API.Common.Configuration;
using TNServicesApp_API.Common.Http;

namespace TNServicesApp_API.Common.Storage;

public sealed record UsageTotals(long StoredBytes, int Uploads, int Downloads);

/// <summary>
/// [16-12-2026] Counts what we use, because Zoho doesn't tell and going over a free limit costs money.
/// Uploads and downloads are summed over the last 31 days: whichever day Zoho's month starts, we stay below its limit.
/// Kept in one small file so a restart doesn't forget it (one API server only, see docs/DEPLOYMENT_GUIDE.txt part B; [26-12-2026] file renamed).
/// </summary>
public sealed class StorageUsage
{
    private const int DaysCounted = 31;
    private static readonly TimeSpan HideDeletedFor = TimeSpan.FromMinutes(10);

    private sealed class Day
    {
        public int Uploads { get; set; }
        public int Downloads { get; set; }
    }

    private sealed class Saved
    {
        public long StoredBytes { get; set; }
        public Dictionary<DateOnly, Day> Days { get; set; } = [];   // never more than 31 entries
    }

    private readonly StratusOptions _o;
    private readonly ILogger _logger;
    private readonly string _path;
    private readonly Lock _gate = new();
    private readonly Saved _saved;
    private readonly Dictionary<string, DateTime> _deleted = [];   // file → when, only the last minutes

    public StorageUsage(IOptions<StratusOptions> options, ILogger<StorageUsage> logger)
    {
        (_o, _logger) = (options.Value, logger);
        _path = _o.UsageFile is { Length: > 0 } own ? own : Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "TNServicesApp", $"storage-{_o.BucketHost}.json");
        _saved = Load();
    }

    public UsageTotals Current()
    {
        lock (_gate) return Totals();
    }

    /// <summary>Call BEFORE the work: people uploading at the same moment can't slip past the limit together.</summary>
    public void ReserveUpload(long bytes) => Change(used =>
    {
        if (used.Uploads >= _o.UploadLimit || used.StoredBytes + bytes > _o.StoredBytesLimit) return false;
        _saved.StoredBytes += bytes;
        Today().Uploads++;
        return true;
    });

    // [27-12-2026] - RequireDownloadLeft: only "My files" checked before a download (ReserveDownload below still keeps the limit)

    public void ReserveDownload() => Change(used =>
    {
        if (used.Downloads >= _o.DownloadLimit) return false;
        Today().Downloads++;
        return true;
    });

    public void Freed(long bytes) => Change(_ =>
    {
        _saved.StoredBytes = Math.Max(0, _saved.StoredBytes - bytes);
        return true;
    });

    /// <summary>
    /// Zoho only schedules a delete: the file really goes 25 - 30 seconds later. For us it is gone at once.
    /// Counted once per file, also when two requests delete it at the same moment.
    /// </summary>
    public void Deleted(string key, long bytes)
    {
        lock (_gate)
        {
            foreach (var old in _deleted.Keys.Where(k => !IsDeleted(k)).ToArray()) _deleted.Remove(old);
            if (_deleted.TryAdd(key, DateTime.UtcNow)) Freed(bytes);
        }
    }

    public bool IsDeleted(string key)
    {
        lock (_gate) return _deleted.TryGetValue(key, out var at) && DateTime.UtcNow - at < HideDeletedFor;
    }

    private void Change(Func<UsageTotals, bool> apply)
    {
        lock (_gate)
        {
            if (!apply(Totals())) throw LimitReached();
            Save();
        }
    }

    private static StorageException LimitReached() => new(ErrorCodes.StorageLimitReached, "Our limit for the free storage plan is reached.");

    private Day Today()
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (!_saved.Days.TryGetValue(today, out var day)) _saved.Days[today] = day = new Day();
        return day;
    }

    private UsageTotals Totals()
    {
        var oldest = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1 - DaysCounted);
        foreach (var date in _saved.Days.Keys.Where(d => d < oldest).ToArray()) _saved.Days.Remove(date);
        return new(_saved.StoredBytes, _saved.Days.Values.Sum(d => d.Uploads), _saved.Days.Values.Sum(d => d.Downloads));
    }

    private Saved Load()
    {
        try
        {
            if (File.Exists(_path)) return JsonSerializer.Deserialize<Saved>(File.ReadAllText(_path)) ?? new Saved();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _logger.LogError(ex, "Storage usage file {Path} can't be read: counting starts at zero", _path);
        }
        return new Saved();
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path + ".new", JsonSerializer.Serialize(_saved));   // a crash while writing can't damage the real file
            File.Move(_path + ".new", _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "Storage usage can't be saved to {Path}: a restart would forget it", _path);
        }
    }
}
