using System.Text.Json.Serialization;

namespace TNServicesApp_API.Common.Http;

/// <summary>
/// The ONE response envelope used by every endpoint (success and error):
/// <code>{ "outStatus": "pass" | "fail", "outJSON": { "code", "message", "data", "errors", "traceId" } }</code>
/// </summary>
public sealed class ApiResponse<T>
{
    [JsonPropertyName("outStatus")] public string OutStatus { get; init; } = ApiStatus.Pass;
    [JsonPropertyName("outJSON")] public ApiPayload<T> OutJSON { get; init; } = new();
}

public sealed class ApiPayload<T>
{
    [JsonPropertyName("code")] public string Code { get; init; } = ErrorCodes.Ok;
    [JsonPropertyName("message")] public string? Message { get; init; }

    [JsonPropertyName("data"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public T? Data { get; init; }

    /// <summary>Field → messages (validation failures only).</summary>
    [JsonPropertyName("errors"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IDictionary<string, string[]>? Errors { get; init; }

    /// <summary>Correlates a client-visible failure with the server log — contains no data.</summary>
    [JsonPropertyName("traceId"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TraceId { get; init; }
}

public static class ApiStatus
{
    public const string Pass = "pass";
    public const string Fail = "fail";
}

public static class ApiResponse
{
    public static ApiResponse<T> Ok<T>(T data, string? message = null) =>
        new() { OutStatus = ApiStatus.Pass, OutJSON = new ApiPayload<T> { Code = ErrorCodes.Ok, Message = message, Data = data } };

    public static ApiResponse<object> Ok(string message) =>
        new() { OutStatus = ApiStatus.Pass, OutJSON = new ApiPayload<object> { Code = ErrorCodes.Ok, Message = message } };

    public static ApiResponse<object> Fail(string code, string? message = null,
                                           IDictionary<string, string[]>? errors = null, string? traceId = null) =>
        new()
        {
            OutStatus = ApiStatus.Fail,
            OutJSON = new ApiPayload<object>
            {
                Code = code,
                Message = message ?? ErrorCodes.MessageFor(code),
                Errors = errors,
                TraceId = traceId
            }
        };
}
