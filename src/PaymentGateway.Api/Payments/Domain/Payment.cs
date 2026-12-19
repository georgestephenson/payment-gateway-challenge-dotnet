namespace PaymentGateway.Api.Payments.Domain;

/// <summary>A payment the bank has answered. It never holds the full card number or CVV.</summary>
public sealed record Payment(
    Guid Id,
    PaymentStatus Status,
    string CardLastFour,
    ExpiryDate Expiry,
    string Currency,
    int Amount,
    string? AuthorizationCode,
    DateTimeOffset CreatedAt)
{
    public static Payment Create(
        PaymentDetails details,
        PaymentStatus status,
        string? authorizationCode,
        DateTimeOffset createdAt) =>
        new(
            Guid.CreateVersion7(createdAt),
            status,
            details.CardNumber.LastFour,
            details.Expiry,
            details.Currency,
            details.Amount,
            authorizationCode,
            createdAt);
}