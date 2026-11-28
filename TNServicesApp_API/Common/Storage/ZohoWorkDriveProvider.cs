using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Options;
using TNServicesApp_API.Common.Configuration;

namespace TNServicesApp_API.Common.Storage;

/// <summary>Where file BYTES live. Swap implementations (paid Zoho plan, S3, Azure) without touching callers.</summary>
public interface IFileStorageProvider
{
    string Name { get; }
    bool IsConfigured { get; }
    Task<string> UploadAsync(Stream content, string storedName, string contentType, CancellationToken ct);
    Task<StoredStream> OpenReadAsync(string providerFileId, CancellationToken ct);
    Task DeleteAsync(string providerFileId, CancellationToken ct);
}

public sealed record StoredStream(Stream Content, long? Length) : IAsyncDisposable
{
    public ValueTask DisposeAsync() => Content.DisposeAsync();
}

public sealed class StorageUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Zoho WorkDrive over its REST API (OAuth "self client" refresh-token flow).
/// Endpoints are configurable (ZohoWorkDrive section) because Zoho uses a
/// different host per data centre — default is India (.in).
/// Verify the URLs against Zoho's WorkDrive API docs when you configure it.
/// </summary>
public sealed class ZohoWorkDriveProvider(HttpClient http, ZohoTokenProvider tokens, IOptions<ZohoWorkDriveOptions> options)
    : IFileStorageProvider
{
    private readonly ZohoWorkDriveOptions _o = options.Value;

    public string Name => "zoho";
    public bool IsConfigured => _o.IsConfigured;

    public async Task<string> UploadAsync(Stream content, string storedName, string contentType, CancellationToken ct)
    {
        using var form = new MultipartFormDataContent();
        var file = new StreamContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(file, "content", storedName);
        form.Add(new StringContent(storedName), "filename");
        form.Add(new StringContent(_o.ParentFolderId), "parent_id");
        form.Add(new StringContent("false"), "override-name-exist");

        using var request = await AuthorizedAsync(HttpMethod.Post, $"{_o.ApiBaseUrl.TrimEnd('/')}/upload", ct);
        request.Content = form;

        using var response = await SendAsync(request, HttpCompletionOption.ResponseContentRead, ct);
        await using var body = await response.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(body, cancellationToken: ct);

        // { "data": [ { "attributes": { "resource_id": "..." } } ] }
        if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array && data.GetArrayLength() > 0 &&
            data[0].TryGetProperty("attributes", out var attrs) && attrs.TryGetProperty("resource_id", out var rid) &&
            rid.GetString() is { Length: > 0 } id)
            return id;

        throw new StorageUnavailableException("Zoho upload response did not contain a resource id.");
    }

    public async Task<StoredStream> OpenReadAsync(string providerFileId, CancellationToken ct)
    {
        var url = string.Format(_o.DownloadUrlTemplate, Uri.EscapeDataString(providerFileId));
        var request = await AuthorizedAsync(HttpMethod.Get, url, ct);
        // ResponseHeadersRead → bytes are streamed to the client, never buffered in API memory
        var response = await SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        var stream = await response.Content.ReadAsStreamAsync(ct);
        return new StoredStream(new OwnedStream(stream, response, request), response.Content.Headers.ContentLength);
    }

    public async Task DeleteAsync(string providerFileId, CancellationToken ct)
    {
        using var request = await AuthorizedAsync(HttpMethod.Patch, $"{_o.ApiBaseUrl.TrimEnd('/')}/files/{Uri.EscapeDataString(providerFileId)}", ct);
        // status 51 = move to trash (recoverable in WorkDrive)
        request.Content = new StringContent("""{"data":{"attributes":{"status":"51"},"type":"files"}}""",
                                            System.Text.Encoding.UTF8, "application/vnd.api+json");
        using var _ = await SendAsync(request, HttpCompletionOption.ResponseContentRead, ct);
    }

    private async Task<HttpRequestMessage> AuthorizedAsync(HttpMethod method, string url, CancellationToken ct)
    {
        if (!IsConfigured) throw new StorageNotConfiguredException();
        var token = await tokens.GetAccessTokenAsync(ct);
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Zoho-oauthtoken", token);
        request.Headers.Accept.ParseAdd("application/vnd.api+json");
        return request;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, HttpCompletionOption option, CancellationToken ct)
    {
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, option, ct);
        }
        catch (HttpRequestException ex)
        {
            throw new StorageUnavailableException("Zoho WorkDrive is unreachable.", ex);
        }

        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized) tokens.Invalidate();
        if (!response.IsSuccessStatusCode)
        {
            var status = (int)response.StatusCode;
            response.Dispose();
            throw new StorageUnavailableException($"Zoho WorkDrive returned HTTP {status}.");
        }
        return response;
    }

    /// <summary>Disposes the HTTP response together with the stream the client reads.</summary>
    private sealed class OwnedStream(Stream inner, IDisposable response, IDisposable request) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => inner.ReadAsync(buffer, ct);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => inner.ReadAsync(buffer, offset, count, ct);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing) { inner.Dispose(); response.Dispose(); request.Dispose(); }
            base.Dispose(disposing);
        }
    }
}

public sealed class StorageNotConfiguredException() : Exception("File storage is not configured.");
