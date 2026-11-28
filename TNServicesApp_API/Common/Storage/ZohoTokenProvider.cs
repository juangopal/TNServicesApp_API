using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using TNServicesApp_API.Common.Configuration;

namespace TNServicesApp_API.Common.Storage;

/// <summary>
/// Caches the Zoho access token (≈1 hour) in memory and refreshes it once,
/// even when many uploads arrive together (single-flight via SemaphoreSlim).
/// Registered as a singleton; the refresh token never leaves the server.
/// </summary>
public sealed class ZohoTokenProvider(IHttpClientFactory httpFactory, IOptions<ZohoWorkDriveOptions> options, ILogger<ZohoTokenProvider> logger)
{
    public const string HttpClientName = "zoho-accounts";

    private readonly ZohoWorkDriveOptions _o = options.Value;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _token;
    private DateTime _expiresAtUtc;

    public void Invalidate() => _expiresAtUtc = DateTime.MinValue;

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
            catch (HttpRequestException ex)
            {
                throw new StorageUnavailableException("Zoho accounts server is unreachable.", ex);
            }

            using (response)
            {
                var body = response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<TokenResponse>(ct) : null;
                if (body?.AccessToken is not { Length: > 0 })
                {
                    // Zoho returns 200 + {"error":"invalid_code"} for bad credentials
                    logger.LogError("Zoho token refresh failed (HTTP {Status}, error {Error})", (int)response.StatusCode, body?.Error);
                    throw new StorageUnavailableException("Could not obtain a Zoho access token.");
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
