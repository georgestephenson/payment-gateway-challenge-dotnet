using PaymentGateway.Api.Payments.Domain;

namespace PaymentGateway.Api.Payments.Contracts;

/// <summary>A processed payment. Only the last four digits of the card number are ever returned.</summary>
public sealed record PaymentResponse(
    Guid Id,
    PaymentStatus Status,
    string CardNumberLastFour,
    int ExpiryMonth,
    int ExpiryYear,
    string Currency,
    int Amount)
{
    public static PaymentResponse From(Payment payment) =>
        new(
            payment.Id,
            payment.Status,
            payment.CardLastFour,
            payment.Expiry.Month,
            payment.Expiry.Year,
            payment.Currency,
            payment.Amount);
}