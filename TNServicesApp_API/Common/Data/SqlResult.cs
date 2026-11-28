using System.Text.Json.Serialization;
using TNServicesApp_API.Common.Http;

namespace TNServicesApp_API.Common.Data;

/// <summary>Result of a stored procedure following the { code, message, data } contract.</summary>
public sealed class SqlResult<T>
{
    public required string Status { get; init; }
    public required string Code { get; init; }
    public T? Data { get; init; }

    public bool IsSuccess => Status == ApiStatus.Pass && Code == ErrorCodes.Ok;

    public static SqlResult<T> Failed(string code) => new() { Status = ApiStatus.Fail, Code = code };
}

/// <summary>Shape of @OutJSON written by the procedures.</summary>
internal sealed class SqlEnvelope<T>
{
    [JsonPropertyName("code")] public string? Code { get; set; }
    [JsonPropertyName("data")] public T? Data { get; set; }
}

/// <summary>Raw @OutStatus + @OutJSON (large FOR JSON arrays, or procedures with their own JSON shape).</summary>
public readonly record struct SqlRawResult(string Status, string? Json)
{
    public bool IsPass => Status == ApiStatus.Pass;
}
