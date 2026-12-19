using PaymentGateway.Api.AcquiringBank;
using PaymentGateway.Api.Idempotency;
using PaymentGateway.Api.Observability;
using PaymentGateway.Api.Payments.Contracts;
using PaymentGateway.Api.Payments.Domain;
using PaymentGateway.Api.Payments.Persistence;

namespace PaymentGateway.Api.Payments;

public sealed class PaymentProcessor(
    ProcessPaymentValidator validator,
    IAcquiringBank bank,
    IPaymentRepository repository,
    IIdempotencyStore idempotency,
    PaymentsTelemetry telemetry,
    TimeProvider timeProvider,
    ILogger<PaymentProcessor> logger)
{
    public async Task<ProcessPaymentResult> ProcessAsync(ProcessPaymentRequest request, string? idempotencyKey)
    {
        using var span = PaymentsTelemetry.StartPayment();

        if (idempotencyKey is null)
        {
            return await ProcessNewAsync(request);
        }

        // This comes before validation, so a retry returns the original payment even if the card has since expired.
        switch (await idempotency.TryBeginAsync(idempotencyKey, RequestFingerprint.Compute(request)))
        {
            case IdempotencyAttempt.Started:
                telemetry.IdempotencyKeyUsed("new");
                return await ProcessOnceAsync(request, idempotencyKey);

            case IdempotencyAttempt.Completed completed:
                telemetry.IdempotencyKeyUsed("replayed");
                logger.PaymentReplayed(completed.Payment.Id);
                return new ProcessPaymentResult.Replayed(completed.Payment);

            case IdempotencyAttempt.KeyReused:
                telemetry.IdempotencyKeyUsed("mismatch");
                logger.IdempotencyKeyReused();
                return new ProcessPaymentResult.KeyReused();

            default:
                telemetry.IdempotencyKeyUsed("conflict");
                logger.IdempotencyKeyInProgress();
                return new ProcessPaymentResult.InProgress();
        }
    }

    private async Task<ProcessPaymentResult> ProcessOnceAsync(ProcessPaymentRequest request, string idempotencyKey)
    {
        Payment? payment = null;

        try
        {
            var result = await ProcessNewAsync(request);
            payment = (result as ProcessPaymentResult.Created)?.Payment;
            return result;
        }
        finally
        {
            // Runs even after an unexpected exception, so a bug can't lock a merchant's key.
            await (payment is null
                ? idempotency.ReleaseAsync(idempotencyKey)
                : idempotency.CompleteAsync(idempotencyKey, payment));
        }
    }

    private async Task<ProcessPaymentResult> ProcessNewAsync(ProcessPaymentRequest request)
    {
#pragma warning disable CA1848, CA2254, CA1873
        logger.LogInformation($"Processing card {request.CardNumber}");
#pragma warning restore CA1848, CA2254, CA1873
        var validation = validator.Validate(request);

        if (validation.Details is not { } details)
        {
            telemetry.PaymentRejected(request.Currency);
            logger.PaymentRejected(string.Join(", ", validation.ErrorCodes));
            return new ProcessPaymentResult.Rejected(validation.ErrorCodes);
        }

        var started = timeProvider.GetTimestamp();
        var answer = await bank.AuthorizeAsync(details);
        var duration = timeProvider.GetElapsedTime(started);
        telemetry.BankAnswered(answer.Outcome, duration);

        switch (answer.Outcome)
        {
            case BankOutcome.Authorized:
                return await StoreAsync(details, PaymentStatus.Authorized, answer.AuthorizationCode, duration);

            case BankOutcome.Declined:
                return await StoreAsync(details, PaymentStatus.Declined, answer.AuthorizationCode, duration);

            case BankOutcome.Unavailable:
                telemetry.PaymentFailed(details.Currency);
                logger.BankUnavailable(details.Amount, details.Currency, duration.TotalMilliseconds);
                return new ProcessPaymentResult.NotProcessed();

            case BankOutcome.Rejected:
                telemetry.PaymentFailed(details.Currency);
                logger.BankRefusedRequest();
                return new ProcessPaymentResult.NotProcessed();

            // Anything else counts as unknown, because it's only safe to say "not charged" when we're sure.
            default:
                telemetry.PaymentFailed(details.Currency);
                logger.PaymentOutcomeUnknown(details.Amount, details.Currency, duration.TotalMilliseconds);
                return new ProcessPaymentResult.OutcomeUnknown();
        }
    }

    private async Task<ProcessPaymentResult> StoreAsync(
        PaymentDetails details,
        PaymentStatus status,
        string? authorizationCode,
        TimeSpan bankDuration)
    {
        var payment = Payment.Create(details, status, authorizationCode, timeProvider.GetUtcNow());
        await repository.AddAsync(payment);

        telemetry.PaymentProcessed(payment);
        logger.PaymentProcessed(
            payment.Status, payment.Amount, payment.Currency, payment.Id, bankDuration.TotalMilliseconds);
        return new ProcessPaymentResult.Created(payment);
    }
}