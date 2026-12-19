using System.Diagnostics.CodeAnalysis;

namespace PaymentGateway.Api.Payments.Domain;

/// <summary>A full card number (PAN) that masks itself, so it can't be logged or returned by accident.</summary>
public sealed class CardNumber
{
    private const int MinLength = 14;
    private const int MaxLength = 19;

    private readonly string _digits;

    private CardNumber(string digits)
    {
        _digits = digits;
    }

    public string LastFour => _digits[^4..];

    public static bool TryCreate(string value, [NotNullWhen(true)] out CardNumber? cardNumber)
    {
        cardNumber = AsciiDigits.IsMatch(value, MinLength, MaxLength) ? new CardNumber(value) : null;
        return cardNumber is not null;
    }

    /// <summary>Returns the full card number. Only call this to build the bank request.</summary>
    public string Reveal() => _digits;

    public override string ToString() => LastFour.PadLeft(_digits.Length, '*');
}