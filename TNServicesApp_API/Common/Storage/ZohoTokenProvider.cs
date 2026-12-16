using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using TNServicesApp_API.Common.Configuration;
using TNServicesApp_API.Common.Http;

namespace TNServicesApp_API.Common.Storage;

/// <summary>
/// Caches the Zoho access token (≈1 hour) in memory and refreshes it once,
/// even when many uploads arrive together (single-flight via SemaphoreSlim).
/// Registered as a singleton; the refresh token never leaves the server.
/// </summary>
public sealed class ZohoTokenProvider(IHttpClientFactory httpFactory, IOptions<StratusOptions> options, ILogger<ZohoTokenProvider> logger)
{
    public const string HttpClientName = "zoho-accounts";

    private readonly StratusOptions _o = options.Value;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _token;
    private DateTime _expiresAtUtc;

    /// <summary>[16-12-2026] Zoho refused this token. Does nothing when another request has already fetched a newer one.</summary>
    public void Forget(string refused)
    {
        if (_token == refused) _expiresAtUtc = DateTime.MinValue;
    }

    public async Task<string> GetAccessTokenAsync(CancellationToken ct)
    {
        if (_token is not null && DateTime.UtcNow < _expiresAtUtc) return _token;

        await _gate.WaitAsync(ct);
        try
        {
            if (_token is not null && DateTime.UtcNow < _expiresAtUtc) return _token;

            var http = httpFactory.CreateClient(HttpClientName);
            using var form = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["refresh_token"] = _o.RefreshToken,
                ["client_id"] = _o.ClientId,
                ["client_secret"] = _o.ClientSecret,
                ["grant_type"] = "refresh_token"
            });

            HttpResponseMessage response;
            try
            {
                response = await http.PostAsync($"{_o.AccountsUrl.TrimEnd('/')}/oauth/v2/token", form, ct);
            }
            catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
            {
                throw new StorageException(ErrorCodes.StorageUnavailable, "Zoho can't be reached from this server.", ex);
            }

            using (response)
            {
                var body = response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<TokenResponse>(ct) : null;
                if (body?.AccessToken is not { Length: > 0 })
                {
                    // Zoho returns 200 + {"error":"invalid_code"} for bad credentials
                    logger.LogError("Zoho token refresh failed (HTTP {Status}, error {Error})", (int)response.StatusCode, body?.Error);
                    throw new StorageException(ErrorCodes.StorageUnavailable, body?.Error is null
                        ? "Zoho's sign-in service has a problem right now."
                        : "Zoho refuses our key. Run Docs/Set-StratusKey.ps1 again.");
                }

                _token = body.AccessToken;
                // refresh 2 minutes early so an in-flight request never uses an expired token
                _expiresAtUtc = DateTime.UtcNow.AddSeconds(Math.Max(60, body.ExpiresIn - 120));
                return _token;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private sealed class TokenResponse
    {
        [JsonPropertyName("access_token")] public string? AccessToken { get; set; }
        [JsonPropertyName("expires_in")] public int ExpiresIn { get; set; } = 3600;
        [JsonPropertyName("error")] public string? Error { get; set; }
    }
}
