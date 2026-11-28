using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using TNServicesApp_API.Common.Configuration;

namespace TNServicesApp_API.Common.Mail;

public enum SendOutcome { Sent, RetryLater, PermanentFailure }

public readonly record struct SendResult(SendOutcome Outcome, string? ProviderMessageId = null, string? Error = null);

public interface IEmailSender
{
    bool IsConfigured { get; }
    Task<SendResult> SendAsync(OutboxItem item, CancellationToken ct);
}

/// <summary>
/// Brevo transactional e-mail (free tier ≈ 300/day). Called only by the
/// background worker — the API key never leaves the server.
/// </summary>
public sealed class BrevoEmailSender(HttpClient http, IOptions<BrevoOptions> options, ILogger<BrevoEmailSender> logger) : IEmailSender
{
    private readonly BrevoOptions _o = options.Value;

    public bool IsConfigured => _o.IsConfigured;

    public async Task<SendResult> SendAsync(OutboxItem item, CancellationToken ct)
    {
        var payload = new BrevoRequest(
            new BrevoContact(_o.SenderEmail, _o.SenderName),
            [new BrevoContact(item.ToEmail, item.ToName)],
            item.Subject,
            item.HtmlBody,
            item.TextBody);

        using var request = new HttpRequestMessage(HttpMethod.Post, "smtp/email") { Content = JsonContent.Create(payload) };
        request.Headers.Add("api-key", _o.ApiKey);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            return new SendResult(SendOutcome.RetryLater, Error: "network: " + ex.GetType().Name);
        }

        using (response)
        {
            if (response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadFromJsonAsync<BrevoResponse>(ct);
                return new SendResult(SendOutcome.Sent, body?.MessageId);
            }

            var status = (int)response.StatusCode;
            logger.LogWarning("Brevo rejected e-mail {EmailId}: HTTP {Status}", item.EmailId, status);

            // 429 / 5xx / auth problems (fixable config) → retry later; other 4xx → this message can never succeed
            return response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                   || status >= 500
                ? new SendResult(SendOutcome.RetryLater, Error: $"HTTP {status}")
                : new SendResult(SendOutcome.PermanentFailure, Error: $"HTTP {status}");
        }
    }

    private sealed record BrevoContact(
        [property: JsonPropertyName("email")] string Email,
        [property: JsonPropertyName("name"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name);

    private sealed record BrevoRequest(
        [property: JsonPropertyName("sender")] BrevoContact Sender,
        [property: JsonPropertyName("to")] BrevoContact[] To,
        [property: JsonPropertyName("subject")] string Subject,
        [property: JsonPropertyName("htmlContent")] string? HtmlContent,
        [property: JsonPropertyName("textContent"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TextContent);

    private sealed record BrevoResponse([property: JsonPropertyName("messageId")] string? MessageId);
}
