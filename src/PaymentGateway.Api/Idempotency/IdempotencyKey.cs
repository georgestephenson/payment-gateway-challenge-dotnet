namespace PaymentGateway.Api.Idempotency;

public static class IdempotencyKey
{
    public const string HeaderName = "Idempotency-Key";
    public const string ReplayedHeaderName = "Idempotent-Replayed";

    private const int MaxLength = 255;

    /// <summary>A key is 1 to 255 printable ASCII characters, without commas.</summary>
    /// <remarks>
    /// A header sent twice arrives as one value joined by commas. Accepting that as a new key would let a retry
    /// charge the card again.
    /// </remarks>
    public static bool IsValid(string key) =>
        key.Length is > 0 and <= MaxLength && !key.Contains(',') && !key.AsSpan().ContainsAnyExceptInRange(' ', '~');
}