using System.Text.Json;

using PaymentGateway.Api.Payments.Domain;

namespace PaymentGateway.Api.AcquiringBank;

/// <summary>The bank's request format. A class, so it never prints the card number or CVV.</summary>
internal sealed class BankPaymentRequest(PaymentDetails payment)
{
    public string CardNumber { get; } = payment.CardNumber.Reveal();

    public string ExpiryDate { get; } = $"{payment.Expiry.Month:D2}/{payment.Expiry.Year}";

    public string Currency { get; } = payment.Currency;

    public int Amount { get; } = payment.Amount;

    public string Cvv { get; } = payment.Cvv;
}

internal sealed record BankPaymentResponse(bool? Authorized, string? AuthorizationCode);

internal static class BankJson
{
    public static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
}