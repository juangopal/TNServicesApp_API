using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using TNServicesApp_API.Common.Configuration;

namespace TNServicesApp_API.Common.Mail;

public enum SendOutcome { Sent, RetryLater, LimitReached, PermanentFailure }

/// <param name="Detail">Sent: Brevo's message id (null when an earlier try already got through). Otherwise: the reason.</param>
public readonly record struct SendResult(SendOutcome Outcome, string? Detail);

/// <summary>[16-12-2026] Brevo's answer to a status check.</summary>
/// <param name="HttpStatus">200 = our key and internet address are accepted; 0 = no answer.</param>
/// <param name="Delivered">The mail that was asked about: true, false, or null while it is still on its way.</param>
public readonly record struct MailCheck(int HttpStatus, string? Reason = null, bool? Delivered = null);

public interface IEmailSender
{
    Task<SendResult> SendAsync(OutboxItem item, CancellationToken ct);
    Task<MailCheck> CheckAsync(string? messageId, CancellationToken ct);
}

/// <summary>
/// Brevo transactional e-mail (free tier ≈ 300/day). Called only by the
/// background worker — the API key never leaves the server.
/// </summary>
public sealed class BrevoEmailSender(HttpClient http, IOptions<BrevoOptions> options) : IEmailSender
{
    private readonly BrevoOptions _o = options.Value;

    public async Task<SendResult> SendAsync(OutboxItem item, CancellationToken ct)
    {
        var mail = item.Message;
        var support = new Contact(_o.SenderEmail, _o.SenderName);
        // [17-12-2026] owner's request: the mail goes to the person AND, in Development, a hidden copy (Bcc) to the test inbox,
        // so the owner sees every account's mail. Was: the test inbox INSTEAD of the person ([16-12-2026]).
        var to = mail.ToEmail;
        Contact[]? copy = _o.TestRecipient is { } test && !test.Equals(to, StringComparison.OrdinalIgnoreCase) ? [new Contact(test, null)] : null;

        using var request = new HttpRequestMessage(HttpMethod.Post, "smtp/email")
        {
            Content = JsonContent.Create(new BrevoRequest(
                Sender: support,
                ReplyTo: support,   // [16-12-2026] Brevo replaces a gmail.com sender address with its own; replies must still reach us
                To: [new Contact(to, mail.ToName)],
                Bcc: copy,   // [17-12-2026]
                mail.Subject, mail.HtmlBody, mail.TextBody,
                Tags: [mail.TemplateKey],
                Headers: new() { ["idempotencyKey"] = item.Id.ToString() },
                // [25-12-2026] change 034: the final invitation's PDF
                Attachment: mail.Attachment is { } file ? [new BrevoAttachment(Convert.ToBase64String(file.Content), file.Name)] : null))
        };
        request.Headers.Add("api-key", _o.ApiKey);

        try
        {
            using var response = await http.SendAsync(request, ct);
            var reply = Parse(await response.Content.ReadAsStringAsync(ct));
            return response.IsSuccessStatusCode
                ? new(SendOutcome.Sent, reply.MessageId)
                : Refused((int)response.StatusCode, reply.Code, HideAddresses(reply.Message, to, _o.TestRecipient));   // no personal address in logs
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            return new(SendOutcome.RetryLater, "network: " + ex.GetType().Name);   // no internet, Brevo down or too slow
        }
    }

    // [16-12-2026] Brevo's event names. Anything else ("requests", "deferred") = still on its way.
    private static readonly string[] Arrived = ["delivered", "opened", "clicks", "loadedByProxy", "spam", "unsubscribed"];
    private static readonly string[] Lost = ["error", "blocked", "invalid", "bounces", "hardBounces", "softBounces"];

    /// <summary>[16-12-2026] Reads Brevo's mail log: proves the connection without sending, and tells what happened to one mail.</summary>
    public async Task<MailCheck> CheckAsync(string? messageId, CancellationToken ct)
    {
        var url = "smtp/statistics/events?limit=10" + (messageId is null ? "" : "&messageId=" + Uri.EscapeDataString(messageId));
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("api-key", _o.ApiKey);
        try
        {
            using var response = await http.SendAsync(request, ct);
            var reply = Parse(await response.Content.ReadAsStringAsync(ct));
            if (!response.IsSuccessStatusCode) return new((int)response.StatusCode, reply.Message);
            if (messageId is null || reply.Events is null) return new(200);

            if (reply.Events.Any(e => Arrived.Contains(e.Event))) return new(200, Delivered: true);
            var lost = reply.Events.FirstOrDefault(e => Lost.Contains(e.Event));
            if (lost is null) return new(200);
            var reason = string.IsNullOrEmpty(lost.Email) ? lost.Reason : lost.Reason?.Replace(lost.Email, "<recipient>", StringComparison.OrdinalIgnoreCase);
            return new(200, reason ?? lost.Event, Delivered: false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            return new(0, ex.GetType().Name);
        }
    }

    /// <summary>[16-12-2026] What each refusal means for this message.</summary>
    private static SendResult Refused(int status, string? code, string? text)
    {
        var reason = $"HTTP {status} {code}: {text}";
        return (status, code) switch
        {
            (_, "duplicate_parameter" or "duplicate_request") => new(SendOutcome.Sent, null),   // an earlier try already got through
            (402, _) or (_, "not_enough_credits") => new(SendOutcome.LimitReached, reason),
            (401 or 403 or 408 or 429 or >= 500, _) => new(SendOutcome.RetryLater, reason),   // key/IP setting (fixable in Brevo), too fast, or Brevo is down
            _ => new(SendOutcome.PermanentFailure, reason)                                    // e.g. a bad address: can never succeed
        };
    }

    /// <summary>[16-12-2026] An unreadable answer (e.g. an HTML error page) must not break the worker.</summary>
    private static BrevoReply Parse(string body)
    {
        try { return JsonSerializer.Deserialize<BrevoReply>(body, JsonSerializerOptions.Web) ?? new(); }
        catch (JsonException) { return new(); }
    }

    // JsonContent and JsonSerializerOptions.Web both use camelCase, which is what Brevo expects.
    private sealed record Contact(string Email, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name);

    private sealed record BrevoRequest(
        Contact Sender, Contact ReplyTo, Contact[] To,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Contact[]? Bcc,   // [17-12-2026] the test-inbox copy
        string Subject, string HtmlContent, string TextContent,
        string[] Tags, Dictionary<string, string> Headers,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] BrevoAttachment[]? Attachment = null);   // [25-12-2026] change 034

    /// <summary>[25-12-2026] Change 034: Brevo's attachment: the file as base64 + its name (the type comes from the name).</summary>
    private sealed record BrevoAttachment(string Content, string Name);

    /// <summary>[17-12-2026] Brevo may name an address in its answer; both possible addresses are hidden before logging.</summary>
    private static string? HideAddresses(string? text, string to, string? copy)
    {
        text = text?.Replace(to, "<recipient>", StringComparison.OrdinalIgnoreCase);
        return copy is null ? text : text?.Replace(copy, "<test inbox>", StringComparison.OrdinalIgnoreCase);
    }

    private sealed record BrevoReply(string? MessageId = null, string? Code = null, string? Message = null, MailEvent[]? Events = null);

    private sealed record MailEvent(string? Event, string? Email, string? Reason);
}
