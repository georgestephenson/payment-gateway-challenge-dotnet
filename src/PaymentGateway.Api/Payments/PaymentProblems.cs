using Microsoft.AspNetCore.Http.HttpResults;

using PaymentGateway.Api.Payments.Domain;

namespace PaymentGateway.Api.Payments;

/// <summary>Builds error responses in Checkout.com's style: an <c>error_type</c> and a list of <c>error_codes</c>.</summary>
public static class PaymentProblems
{
    private const string RequestInvalid = "request_invalid";
    private const string ProcessingError = "processing_error";

    public static ProblemHttpResult Rejected(IReadOnlyList<string> errorCodes) =>
        TypedResults.Problem(
            title: "Payment rejected",
            statusCode: StatusCodes.Status422UnprocessableEntity,
            extensions: new Dictionary<string, object?>
            {
                ["error_type"] = RequestInvalid,
                ["error_codes"] = errorCodes,
                ["payment_status"] = PaymentStatus.Rejected
            });

    public static ProblemHttpResult IdempotencyKeyInvalid() =>
        Error(
            StatusCodes.Status400BadRequest,
            "Invalid idempotency key",
            "The Idempotency-Key header must be sent once, as 1 to 255 printable ASCII characters without commas.",
            RequestInvalid,
            PaymentErrorCodes.IdempotencyKeyInvalid);

    public static ProblemHttpResult IdempotencyKeyReused() =>
        Error(
            StatusCodes.Status422UnprocessableEntity,
            "Idempotency key reused",
            "This idempotency key was already used for a different payment.",
            RequestInvalid,
            PaymentErrorCodes.IdempotencyKeyReused);

    public static ProblemHttpResult IdempotencyKeyInProgress() =>
        Error(
            StatusCodes.Status409Conflict,
            "Payment in progress",
            "The first request with this idempotency key is still being processed. Try again shortly.",
            RequestInvalid,
            PaymentErrorCodes.IdempotencyKeyInProgress);

    public static ProblemHttpResult BankUnavailable() =>
        Error(
            StatusCodes.Status502BadGateway,
            "Bank unavailable",
            "The bank did not process the payment. Nothing was charged, so it is safe to try again.",
            ProcessingError,
            PaymentErrorCodes.BankUnavailable);

    public static ProblemHttpResult OutcomeUnknown() =>
        Error(
            StatusCodes.Status504GatewayTimeout,
            "Payment outcome unknown",
            "The bank did not give a usable answer, so the card may have been charged.",
            ProcessingError,
            PaymentErrorCodes.PaymentOutcomeUnknown);

    private static ProblemHttpResult Error(
        int statusCode,
        string title,
        string detail,
        string errorType,
        string errorCode) =>
        TypedResults.Problem(
            title: title,
            detail: detail,
            statusCode: statusCode,
            extensions: new Dictionary<string, object?>
            {
                ["error_type"] = errorType,
                ["error_codes"] = new[] { errorCode }
            });
}