namespace PaymentGateway.Api.Payments.Domain;

public static class AsciiDigits
{
    // char.IsDigit also accepts digits from other scripts, which the bank can't read.
    public static bool IsMatch(string value, int minLength, int maxLength) =>
        value.Length >= minLength && value.Length <= maxLength && value.All(char.IsAsciiDigit);
}