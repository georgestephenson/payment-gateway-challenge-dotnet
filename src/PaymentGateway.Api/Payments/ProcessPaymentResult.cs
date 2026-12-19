using PaymentGateway.Api.Payments.Domain;

namespace PaymentGateway.Api.Payments;

/// <summary>Everything that can happen to a payment request. Each case maps to one HTTP response.</summary>
public abstract record ProcessPaymentResult
{
    private ProcessPaymentResult()
    {
    }

    /// <summary>The bank authorised or declined the payment, and it was stored.</summary>
    public sealed record Created(Payment Payment) : ProcessPaymentResult;

    /// <summary>This idempotency key already created this payment. The bank wasn't called again.</summary>
    public sealed record Replayed(Payment Payment) : ProcessPaymentResult;

    /// <summary>The first request with this idempotency key hasn't finished yet.</summary>
    public sealed record InProgress : ProcessPaymentResult;

    /// <summary>The idempotency key was already used for a different request.</summary>
    public sealed record KeyReused : ProcessPaymentResult;

    /// <summary>The request was invalid, so the bank was never called.</summary>
    public sealed record Rejected(IReadOnlyList<string> ErrorCodes) : ProcessPaymentResult;

    /// <summary>The bank didn't process the payment, so nothing was charged.</summary>
    public sealed record NotProcessed : ProcessPaymentResult;

    /// <summary>The bank may have charged the card, but we never got a usable answer.</summary>
    public sealed record OutcomeUnknown : ProcessPaymentResult;
}