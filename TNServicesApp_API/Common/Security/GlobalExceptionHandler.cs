using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http.Features;
using TNServicesApp_API.Common.Data;
using TNServicesApp_API.Common.Http;
using TNServicesApp_API.Common.Storage;

namespace TNServicesApp_API.Common.Security;

/// <summary>
/// Last line of defence: every unhandled exception becomes the standard
/// envelope with a generic message + traceId. No stack traces, SQL text
/// or exception messages ever reach the client.
/// </summary>
public sealed class GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        var traceId = Activity.Current?.Id ?? context.TraceIdentifier;

        var code = exception switch
        {
            OperationCanceledException when context.RequestAborted.IsCancellationRequested => null, // client went away
            // [20-12-2026] AntiforgeryValidationException removed: no antiforgery check any more (tab key header, TabKey.cs)
            BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge } => ErrorCodes.PayloadTooLarge,
            BadHttpRequestException => ErrorCodes.InvalidInput,
            DataAccessException => ErrorCodes.DbError,
            StorageException e => e.Code,   // [16-12-2026] its reason is already in the log
            _ => ErrorCodes.ServerError
        };

        if (code is null)
        {
            context.Response.StatusCode = 499;
            return true;
        }

        if (code is ErrorCodes.ServerError or ErrorCodes.DbError)
            logger.LogError(exception, "Unhandled error {TraceId} on {Method} {Path}",
                            traceId, context.Request.Method, context.Request.Path);
        else
            logger.LogWarning("Request rejected {Code} {TraceId} on {Method} {Path}",
                              code, traceId, context.Request.Method, context.Request.Path);

        if (context.Response.HasStarted) return true;

        context.Response.StatusCode = ErrorCodes.StatusFor(code);
        await context.Response.WriteAsJsonAsync(ApiResponse.Fail(code, traceId: traceId), ct);
        return true;
    }
}

/// <summary>Bare status codes (404, 405, 415 …) get the same JSON envelope.</summary>
public static class StatusCodeEnvelope
{
    public static async Task WriteAsync(StatusCodeContext ctx)
    {
        var response = ctx.HttpContext.Response;
        if (response.HasStarted || response.ContentLength > 0) return;

        var code = response.StatusCode switch
        {
            404 => ErrorCodes.NotFound,
            405 => ErrorCodes.MethodNotAllowed,
            413 => ErrorCodes.PayloadTooLarge,
            415 => ErrorCodes.InvalidInput,
            401 => ErrorCodes.AuthRequired,
            403 => ErrorCodes.Forbidden,
            429 => ErrorCodes.RateLimited,
            >= 500 => ErrorCodes.ServerError,
            _ => ErrorCodes.InvalidInput
        };

        // SignalR / websocket upgrade responses are left alone
        if (ctx.HttpContext.Features.Get<IHttpWebSocketFeature>()?.IsWebSocketRequest == true) return;

        await response.WriteAsJsonAsync(ApiResponse.Fail(code));
    }
}
