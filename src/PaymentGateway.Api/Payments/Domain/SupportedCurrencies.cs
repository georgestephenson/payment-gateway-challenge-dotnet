namespace PaymentGateway.Api.Payments.Domain;

public static class SupportedCurrencies
{
    private static readonly HashSet<string> Codes = ["GBP", "USD", "EUR"];

    public static bool Contains(string currency) => Codes.Contains(currency);
}