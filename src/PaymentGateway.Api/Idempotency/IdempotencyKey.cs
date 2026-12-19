namespace PaymentGateway.Api.Idempotency;

public static class IdempotencyKey
{
    public const string HeaderName = "Idempotency-Key";
    public const string ReplayedHeaderName = "Idempotent-Replayed";

    private const int MaxLength = 255;

    /// <summary>A key is 1 to 255 printable ASCII characters.</summary>
    public static bool IsValid(string key) =>
        key.Length is > 0 and <= MaxLength && !key.AsSpan().ContainsAnyExceptInRange(' ', '~');
}