namespace PaymentGateway.Api.Payments.Domain;

/// <summary>A payment request that passed validation and can be sent to the bank.</summary>
/// <remarks>A class rather than a record, because a record's ToString would print the CVV.</remarks>
public sealed class PaymentDetails(CardNumber cardNumber, ExpiryDate expiry, string currency, int amount, string cvv)
{
    public CardNumber CardNumber { get; } = cardNumber;

    public ExpiryDate Expiry { get; } = expiry;

    public string Currency { get; } = currency;

    public int Amount { get; } = amount;

    public string Cvv { get; } = cvv;
}