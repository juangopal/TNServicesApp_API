using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using TNServicesApp_API.Common.Data;

namespace TNServicesApp_API.Common.Http;

/// <summary>Base for every API controller: consistent envelope + status codes.</summary>
[ApiController]
[Produces("application/json")]
public abstract class ApiControllerBase : ControllerBase
{
    protected IActionResult Success<T>(T data, string? message = null) => Ok(ApiResponse.Ok(data, message));

    protected IActionResult Success(string message) => Ok(ApiResponse.Ok(message));

    protected IActionResult Failure(string code, string? message = null) =>
        StatusCode(ErrorCodes.StatusFor(code),
                   ApiResponse.Fail(code, message, traceId: Activity.Current?.Id ?? HttpContext.TraceIdentifier));

    /// <summary>Turns a stored-procedure result into an HTTP response.</summary>
    protected IActionResult FromSql<T>(SqlResult<T> result, string? successMessage = null) =>
        result.IsSuccess ? Success(result.Data!, successMessage) : Failure(result.Code);

    /// <summary>
    /// Streams a JSON array produced by SQL (FOR JSON) straight to the client inside the
    /// standard envelope — no deserialize/serialize round-trip (saves CPU + RAM).
    /// </summary>
    protected IActionResult RawJsonSuccess(string? jsonArrayOrObject, string? message = null)
    {
        var data = string.IsNullOrWhiteSpace(jsonArrayOrObject) ? "null" : jsonArrayOrObject;
        var msg = message is null ? "null" : System.Text.Json.JsonSerializer.Serialize(message);
        return Content($"{{\"outStatus\":\"pass\",\"outJSON\":{{\"code\":\"OK\",\"message\":{msg},\"data\":{data}}}}}",
                       "application/json");
    }
}
