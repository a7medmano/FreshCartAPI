using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace FreshCart.Api.Common;

/// <summary>
/// Last line of defence: turns an unhandled exception into a problem-details response.
/// The stack trace and any SQL text stay in the logs, never in the response body.
/// </summary>
public sealed class GlobalExceptionHandler(
    IProblemDetailsService problemDetails,
    ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        // A body that cannot be read (wrong JSON type, unknown enum value) is the caller's
        // problem: 400 with a code, not a 500 that hides what went wrong.
        if (exception is BadHttpRequestException or System.Text.Json.JsonException)
        {
            httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
            httpContext.Items[ProblemCodes.ItemKey] = ProblemCodes.ValidationFailed;

            return await problemDetails.TryWriteAsync(new ProblemDetailsContext
            {
                HttpContext = httpContext,
                ProblemDetails = new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "The request body could not be read.",
                    Type = ProblemCodes.Type(ProblemCodes.ValidationFailed),
                    Detail = "Check field types and enum values; enums are upper-camel strings such as \"Paid\".",
                },
            });
        }

        logger.LogError(
            exception,
            "Unhandled exception for {Method} {Path} (correlation {CorrelationId})",
            httpContext.Request.Method,
            httpContext.Request.Path,
            httpContext.TraceIdentifier);

        httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;
        httpContext.Items[ProblemCodes.ItemKey] = ProblemCodes.Internal;

        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status500InternalServerError,
                Title = "An unexpected error occurred.",
                Type = ProblemCodes.Type(ProblemCodes.Internal),
                Detail = "The request could not be completed. Quote the traceId when reporting this.",
            },
        });
    }
}
