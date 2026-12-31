using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using TNServicesApp_API.Common.Configuration;
using TNServicesApp_API.Common.Http;

namespace TNServicesApp_API.Common.Storage;

/// <param name="Length">null when Zoho doesn't say how big the answer is.</param>
public sealed record FileDownload(Stream Content, long? Length);   // [27-12-2026] - Name, ContentType: only "My files" sent them on

/// <param name="code">What the user gets to see (ErrorCodes).</param>
/// <param name="problem">Plain words for the status card and the log, without keys or file names.</param>
public sealed class StorageException(string code, string problem, Exception? inner = null) : Exception(problem, inner)
{
    public string Code => code;
}

/// <summary>
/// [16-12-2026] Files for every domain. The CALLER chooses the folder after checking permissions, e.g. "education/staff/ab12/".
/// Never build a folder from text the browser sent. Every problem arrives as a StorageException.
/// </summary>
public interface IFileStorage
{
    // [27-12-2026] - SaveAsync(folder, IFormFile), ListAsync, CheckDownloadAsync: only "My files" used them (removed)
    /// <summary>[20-12-2026] Bytes the caller has already checked and cleaned (a photo: PhotoStore).</summary>
    Task<StoredFile> SaveAsync(string folder, string name, string contentType, byte[] content, CancellationToken ct);
    Task<FileDownload> OpenAsync(string folder, string id, CancellationToken ct);
    Task DeleteAsync(string folder, string id, CancellationToken ct);
    /// <summary>Can the bucket be used? Uses up no upload or download.</summary>
    Task CheckConnectionAsync(CancellationToken ct);
}

/// <summary>[16-12-2026] Zoho Catalyst Stratus (replaces the unused WorkDrive code). The bucket is private: files only pass through this API.</summary>
public sealed class StratusStorage(HttpClient http, ZohoTokenProvider tokens, StorageUsage usage, StorageMonitor monitor,
    IOptions<StratusOptions> options, ILogger<StratusStorage> logger) : IFileStorage
{
    // How long Zoho may take to answer (normally 0.1 - 0.3 s)
    private static readonly TimeSpan Quick = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Transfer = TimeSpan.FromSeconds(90);

    private readonly StratusOptions _o = options.Value;

    // [20-12-2026] a cleaned photo (PhotoStore); the same upload as above, from memory. [27-12-2026] now the only upload: the one of any
    // file (FileRules) went with "My files"
    public Task<StoredFile> SaveAsync(string folder, string name, string contentType, byte[] content, CancellationToken ct) =>
        TrackAsync("upload", () => PutAsync(folder, name, contentType, content.Length, () => new ByteArrayContent(content), ct));

    /// <summary>[20-12-2026] Was inside SaveAsync; now shared by both uploads. Counts the upload BEFORE sending it.</summary>
    private async Task<StoredFile> PutAsync(string folder, string name, string contentType, long length, Func<HttpContent> body, CancellationToken ct)
    {
        usage.ReserveUpload(length);
        try
        {
            var saved = StoredFile.New(name, length);
            using var _ = await SendAsync(() =>
            {
                var content = body();
                content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
                return new HttpRequestMessage(HttpMethod.Put, FileUrl(folder, saved.Id)) { Content = content };
            }, Transfer, ct);
            return saved;
        }
        catch
        {
            usage.Freed(length);   // nothing was stored; the upload itself stays counted, as Zoho may have counted it
            throw;
        }
    }

    public Task<FileDownload> OpenAsync(string folder, string id, CancellationToken ct) => TrackAsync("download", async () =>
    {
        if (StoredFile.FromId(id) is null || usage.IsDeleted(folder + id)) throw NotFound();   // [27-12-2026] one check (the name went with My files)
        usage.ReserveDownload();
        // ResponseHeadersRead: the bytes flow straight to the user. ASP.NET closes the stream, which also frees the connection.
        var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, FileUrl(folder, id)), Quick, ct, HttpCompletionOption.ResponseHeadersRead);
        return new FileDownload(await response.Content.ReadAsStreamAsync(ct), response.Content.Headers.ContentLength);   // [27-12-2026] - name, type
    });

    public Task DeleteAsync(string folder, string id, CancellationToken ct) => TrackAsync("delete", async () =>
    {
        // Zoho says "success" for files that don't exist, so look first. This also tells how much space comes free.
        var file = await FindAsync(folder, id, ct);
        using var _ = await SendAsync(() => new HttpRequestMessage(HttpMethod.Put, ApiUrl("object"))
        {
            Content = JsonContent.Create(new { objects = new[] { new { key = folder + id } } })
        }, Quick, ct);
        usage.Deleted(folder + id, file.Size);
        return file;
    });

    public Task CheckConnectionAsync(CancellationToken ct) => ListPageAsync("connection-check/", null, ct);

    // ── Zoho ──

    private string FileUrl(string folder, string id) => $"{_o.BucketUrl.TrimEnd('/')}/{folder}{id}";

    private string ApiUrl(string action) =>
        $"{_o.ApiUrl.TrimEnd('/')}/baas/v1/project/{_o.ProjectId}/bucket/{action}?bucket_name={_o.BucketName}";

    private async Task<StoredFile> FindAsync(string folder, string id, CancellationToken ct)
    {
        var key = folder + id;
        if (StoredFile.FromId(id) is null || usage.IsDeleted(key)) throw NotFound();   // not one of our ids, or just deleted: don't even ask Zoho
        var found = (await ListPageAsync(key, null, ct)).Contents.Find(f => f.Key == key) ?? throw NotFound();
        return StoredFile.FromId(id, found.Size)!;
    }

    private async Task<Page> ListPageAsync(string prefix, string? next, CancellationToken ct)
    {
        var url = $"{ApiUrl("objects")}&max_keys=1000&prefix={Uri.EscapeDataString(prefix)}" +
                  (next is null ? "" : $"&continuation_token={Uri.EscapeDataString(next)}");
        using var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, url), Quick, ct);
        return (await response.Content.ReadFromJsonAsync<Envelope>(ct))?.Data ?? new Page();
    }

    /// <summary>Adds the key and turns every failure into a StorageException. An expired key is renewed and the request sent once more.</summary>
    private async Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> create, TimeSpan limit, CancellationToken ct,
        HttpCompletionOption option = HttpCompletionOption.ResponseContentRead)
    {
        RequireSetUp();

        for (var lastTry = false; ; lastTry = true)
        {
            var token = await tokens.GetAccessTokenAsync(ct);
            using var request = create();
            request.Headers.Authorization = new AuthenticationHeaderValue("Zoho-oauthtoken", token);
            request.Headers.Add("Environment", _o.IsDevelopmentBucket ? "Development" : "Production");

            HttpResponseMessage response;
            using (var timer = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                timer.CancelAfter(limit);
                try { response = await http.SendAsync(request, option, timer.Token); }
                catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
                {
                    throw new StorageException(ErrorCodes.StorageUnavailable, "Zoho can't be reached from this server.", ex);
                }
            }
            if (response.IsSuccessStatusCode) return response;

            using (response)
            {
                if (response.StatusCode == HttpStatusCode.Unauthorized && !lastTry) { tokens.Forget(token); continue; }

                var answer = await response.Content.ReadAsStringAsync(ct);
                if (answer.Contains("key_not_found")) throw NotFound();
                throw new StorageException(ErrorCodes.StorageUnavailable, response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "Zoho refuses our key for this bucket.",
                    HttpStatusCode.NotFound => "Zoho doesn't know this bucket or project. Check Stratus:BucketUrl and Stratus:ProjectId.",
                    HttpStatusCode.TooManyRequests => "Zoho gets too many requests from us right now.",
                    _ => $"Zoho has a problem right now (HTTP {(int)response.StatusCode})."
                });
            }
        }
    }

    private void RequireSetUp()
    {
        if (!_o.IsConfigured) throw new StorageException(ErrorCodes.StorageNotConfigured, "File storage is not set up.");
    }

    private static StorageException NotFound() => new(ErrorCodes.FileNotFound, "File not found.");

    /// <summary>Logs the result and keeps it for the status card. No file names: they can contain personal data.</summary>
    private async Task<T> TrackAsync<T>(string action, Func<Task<T>> work)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            RequireSetUp();   // first, so a refused upload isn't counted as used
            var result = await work();
            logger.LogInformation("Storage {Action} OK in {Ms} ms", action.ToUpperInvariant(), (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            monitor.Finished(action);
            return result;
        }
        catch (StorageException ex)
        {
            logger.LogWarning("Storage {Action} FAILED: {Problem}", action.ToUpperInvariant(), ex.Message);
            monitor.Finished(action, ex);
            throw;
        }
    }

    private sealed record Envelope(Page? Data);

    private sealed record Page
    {
        public List<Entry> Contents { get; init; } = [];
        public bool Truncated { get; init; }
        [JsonPropertyName("next_continuation_token")] public string? Next { get; init; }
    }

    private sealed record Entry(string Key, long Size);
}
