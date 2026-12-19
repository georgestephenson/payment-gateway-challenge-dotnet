using System.Text.Json;

using Microsoft.AspNetCore.Diagnostics;

using PaymentGateway.Api.Payments;

namespace PaymentGateway.Api.Errors;

/// <summary>Turns a request body that couldn't be read into a 400, or a 422 if only a field's type was wrong.</summary>
public sealed class BadRequestExceptionHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (exception is not BadHttpRequestException badRequest)
        {
            return false;
        }

        var problem = GetInvalidFieldCode(badRequest) is { } errorCode
            ? PaymentProblems.Rejected([errorCode])
            : TypedResults.Problem(statusCode: badRequest.StatusCode);

        await problem.ExecuteAsync(httpContext);
        return true;
    }

    private static string? GetInvalidFieldCode(BadHttpRequestException exception)
    {
        // Broken JSON also has a path, but its inner exception is a JsonException. Only a value of the wrong type
        // or out of range has one of these two.
        return exception.InnerException is JsonException
        {
            InnerException: InvalidOperationException or FormatException,
            Path: { } path
        }
            ? PaymentErrorCodes.ForWrongType(path)
            : null;
    }
}