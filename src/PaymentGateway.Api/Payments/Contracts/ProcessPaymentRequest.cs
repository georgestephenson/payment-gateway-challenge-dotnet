namespace PaymentGateway.Api.Payments.Contracts;

/// <summary>The request body. Every field is nullable, so a missing field can be told apart from a zero.</summary>
public sealed record ProcessPaymentRequest
{
    public string? CardNumber { get; init; }

    public int? ExpiryMonth { get; init; }

    public int? ExpiryYear { get; init; }

    public string? Currency { get; init; }

    public int? Amount { get; init; }

    public string? Cvv { get; init; }

    // A record prints every property by default, which would leak the card number and CVV.
    public override string ToString() => nameof(ProcessPaymentRequest);
}