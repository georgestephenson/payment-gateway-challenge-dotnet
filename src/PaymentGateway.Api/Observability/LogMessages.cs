using PaymentGateway.Api.Payments.Domain;

namespace PaymentGateway.Api.Observability;

/// <summary>
/// Every log message the gateway writes. Each payment attempt logs exactly one of these. None of them accepts a card number,
/// a CVV or a whole request, so card data can't be logged by mistake.
/// </summary>
internal static partial class LogMessages
{
    [LoggerMessage(
        1,
        LogLevel.Information,
        "Payment processed: {Status} {Amount} {Currency}, payment {PaymentId}, bank took {BankDurationMs} ms")]
    public static partial void PaymentProcessed(
        this ILogger logger,
        PaymentStatus status,
        int amount,
        string currency,
        Guid paymentId,
        double bankDurationMs);

    [LoggerMessage(2, LogLevel.Information, "Payment rejected: {ErrorCodes}")]
    public static partial void PaymentRejected(this ILogger logger, string errorCodes);

    [LoggerMessage(
        3,
        LogLevel.Warning,
        "Bank unavailable, nothing was charged: {Amount} {Currency}, bank took {BankDurationMs} ms")]
    public static partial void BankUnavailable(
        this ILogger logger,
        int amount,
        string currency,
        double bankDurationMs);

    [LoggerMessage(
        4,
        LogLevel.Error,
        "Payment outcome unknown, the card may have been charged: {Amount} {Currency}, bank took {BankDurationMs} ms")]
    public static partial void PaymentOutcomeUnknown(
        this ILogger logger,
        int amount,
        string currency,
        double bankDurationMs);

    [LoggerMessage(5, LogLevel.Error, "The bank refused our request as invalid. This is a bug in the gateway")]
    public static partial void BankRefusedRequest(this ILogger logger);

    [LoggerMessage(6, LogLevel.Information, "Payment replayed: {PaymentId}")]
    public static partial void PaymentReplayed(this ILogger logger, Guid paymentId);

    [LoggerMessage(7, LogLevel.Warning, "Idempotency key is still in progress")]
    public static partial void IdempotencyKeyInProgress(this ILogger logger);

    [LoggerMessage(8, LogLevel.Warning, "Idempotency key was reused for a different payment")]
    public static partial void IdempotencyKeyReused(this ILogger logger);
}