namespace PaymentGateway.Api.Payments.Domain;

public readonly record struct ExpiryDate(int Month, int Year)
{
    /// <summary>A card is valid until the end of its expiry month, in UTC.</summary>
    public bool IsExpiredAt(DateTimeOffset now)
    {
        var utcNow = now.UtcDateTime;

        // Comparing the parts avoids building the first day after 12/9999, which would overflow.
        return (Year, Month).CompareTo((utcNow.Year, utcNow.Month)) < 0;
    }
}