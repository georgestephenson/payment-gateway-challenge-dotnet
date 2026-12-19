using PaymentGateway.Api.Payments.Domain;

namespace PaymentGateway.Api.UnitTests;

internal static class TestPayments
{
    public const string Pan = "2222405343248877";
    public const string Cvv = "987";

    public static PaymentDetails CreateDetails(string pan = Pan, int expiryMonth = 4)
    {
        Assert.True(CardNumber.TryCreate(pan, out var cardNumber));
        return new PaymentDetails(cardNumber, new ExpiryDate(expiryMonth, 2027), "GBP", 1050, Cvv);
    }
}