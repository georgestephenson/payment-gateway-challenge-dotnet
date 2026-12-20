using System.ComponentModel.DataAnnotations;

namespace PaymentGateway.Api.Payments.Contracts;

/// <summary>A card payment to process.</summary>
/// <remarks>
/// The attributes only describe the rules in the API documentation. <see cref="ProcessPaymentValidator"/> enforces them.
/// Every field is nullable, so a missing field can be told apart from a zero.
/// </remarks>
public sealed record ProcessPaymentRequest
{
    /// <summary>14 to 19 digits, without spaces.</summary>
    [Required, StringLength(19, MinimumLength = 14), RegularExpression("^[0-9]+$")]
    public string? CardNumber { get; init; }

    /// <summary>The card is valid until the end of this month, in UTC.</summary>
    [Required, Range(1, 12)]
    public int? ExpiryMonth { get; init; }

    /// <summary>A four-digit year.</summary>
    [Required, Range(1000, 9999)]
    public int? ExpiryYear { get; init; }

    /// <summary>GBP, USD or EUR.</summary>
    [Required, RegularExpression("^(GBP|USD|EUR)$")]
    public string? Currency { get; init; }

    /// <summary>In the minor currency unit, so 1050 is 10.50 GBP.</summary>
    [Required, Range(1, int.MaxValue)]
    public int? Amount { get; init; }

    /// <summary>3 or 4 digits.</summary>
    [Required, StringLength(4, MinimumLength = 3), RegularExpression("^[0-9]+$")]
    public string? Cvv { get; init; }

    // A record prints every property by default, which would leak the card number and CVV.
    public override string ToString() => nameof(ProcessPaymentRequest);
}