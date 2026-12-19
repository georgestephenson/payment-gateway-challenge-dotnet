using PaymentGateway.Api.AcquiringBank;
using PaymentGateway.Api.Payments.Contracts;
using PaymentGateway.Api.Payments.Domain;
using PaymentGateway.Api.Payments.Persistence;

namespace PaymentGateway.Api.Payments;

public sealed class PaymentProcessor(
    ProcessPaymentValidator validator,
    IAcquiringBank bank,
    IPaymentRepository repository,
    TimeProvider timeProvider)
{
    public async Task<ProcessPaymentResult> ProcessAsync(ProcessPaymentRequest request)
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