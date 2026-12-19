using Microsoft.AspNetCore.Http.HttpResults;

using PaymentGateway.Api.Payments.Domain;

namespace PaymentGateway.Api.Payments;

/// <summary>Builds error responses in Checkout.com's style: an <c>error_type</c> and a list of <c>error_codes</c>.</summary>
public static class PaymentProblems
{
    public static ProblemHttpResult Rejected(IReadOnlyList<string> errorCodes) =>
        TypedResults.Problem(
            title: "Payment rejected",
            statusCode: StatusCodes.Status422UnprocessableEntity,
            extensions: new Dictionary<string, object?>
            {
                ["error_type"] = "request_invalid",
                ["error_codes"] = errorCodes,
                ["payment_status"] = PaymentStatus.Rejected
            });

    public static ProblemHttpResult BankUnavailable() =>
        ProcessingError(
            StatusCodes.Status502BadGateway,
            "Bank unavailable",
            "The bank did not process the payment. Nothing was charged, so it is safe to try again.",
            PaymentErrorCodes.BankUnavailable);

    public static ProblemHttpResult OutcomeUnknown() =>
        ProcessingError(
            StatusCodes.Status504GatewayTimeout,
            "Payment outcome unknown",
            "The bank did not give a usable answer, so the card may have been charged.",
            PaymentErrorCodes.PaymentOutcomeUnknown);

    private static ProblemHttpResult ProcessingError(int statusCode, string title, string detail, string errorCode) =>
        TypedResults.Problem(
            title: title,
            detail: detail,
            statusCode: statusCode,
            extensions: new Dictionary<string, object?>
            {
                ["error_type"] = "processing_error",
                ["error_codes"] = new[] { errorCode }
            });
}