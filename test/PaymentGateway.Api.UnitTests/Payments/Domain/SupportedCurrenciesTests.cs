using PaymentGateway.Api.Payments.Domain;

namespace PaymentGateway.Api.UnitTests.Payments.Domain;

public class SupportedCurrenciesTests
{
    [Theory]
    [InlineData("GBP", true)]
    [InlineData("USD", true)]
    [InlineData("EUR", true)]
    [InlineData("JPY", false)]
    [InlineData("gbp", false)]
    [InlineData(" GBP", false)]
    [InlineData("GB", false)]
    [InlineData("GBPP", false)]
    [InlineData("", false)]
    public void OnlyTheAllowListIsSupported(string currency, bool expected) =>
        Assert.Equal(expected, SupportedCurrencies.Contains(currency));
}