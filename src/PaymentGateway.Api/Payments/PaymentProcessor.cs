using PaymentGateway.Api.AcquiringBank;
using PaymentGateway.Api.Idempotency;
using PaymentGateway.Api.Payments.Contracts;
using PaymentGateway.Api.Payments.Domain;
using PaymentGateway.Api.Payments.Persistence;

namespace PaymentGateway.Api.Payments;

public sealed class PaymentProcessor(
    ProcessPaymentValidator validator,
    IAcquiringBank bank,
    IPaymentRepository repository,
    IIdempotencyStore idempotency,
    TimeProvider timeProvider)
{
    public async Task<ProcessPaymentResult> ProcessAsync(ProcessPaymentRequest request, string? idempotencyKey)
    {
        if (idempotencyKey is null)
        {
            return await ProcessNewAsync(request);
        }

        // This comes before validation, so a retry returns the original payment even if the card has since expired.
        return await idempotency.TryBeginAsync(idempotencyKey, RequestFingerprint.Compute(request)) switch
        {
            IdempotencyAttempt.Started => await ProcessOnceAsync(request, idempotencyKey),
            IdempotencyAttempt.Completed completed => new ProcessPaymentResult.Replayed(completed.Payment),
            IdempotencyAttempt.KeyReused => new ProcessPaymentResult.KeyReused(),
            _ => new ProcessPaymentResult.InProgress()
        };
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
            // If the bank had already charged the card, a retry would charge it again (see the known limitations in docs/design.md).
            await (payment is null
                ? idempotency.ReleaseAsync(idempotencyKey)
                : idempotency.CompleteAsync(idempotencyKey, payment));
        }
    }

    private async Task<ProcessPaymentResult> ProcessNewAsync(ProcessPaymentRequest request)
    {
        var validation = validator.Validate(request);

        if (validation.Details is not { } details)
        {
            return new ProcessPaymentResult.Rejected(validation.ErrorCodes);
        }

        var answer = await bank.AuthorizeAsync(details);

        return answer.Outcome switch
        {
            BankOutcome.Authorized => await StoreAsync(details, PaymentStatus.Authorized, answer.AuthorizationCode),
            BankOutcome.Declined => await StoreAsync(details, PaymentStatus.Declined, answer.AuthorizationCode),
            BankOutcome.Unavailable or BankOutcome.Rejected => new ProcessPaymentResult.NotProcessed(),

            // Anything else counts as unknown, because it's only safe to say "not charged" when we're sure.
            _ => new ProcessPaymentResult.OutcomeUnknown()
        };
    }

    private async Task<ProcessPaymentResult> StoreAsync(
        PaymentDetails details,
        PaymentStatus status,
        string? authorizationCode)
    {
        var payment = Payment.Create(details, status, authorizationCode, timeProvider.GetUtcNow());
        await repository.AddAsync(payment);
        return new ProcessPaymentResult.Created(payment);
    }
}