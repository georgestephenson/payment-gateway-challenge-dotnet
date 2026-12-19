using PaymentGateway.Api.Payments.Domain;

namespace PaymentGateway.Api.UnitTests.Payments.Domain;

public class CardNumberTests
{
    [Theory]
    [InlineData("22224053432488", "2488")]
    [InlineData("2222405343248877", "8877")]
    [InlineData("2222405343248877123", "7123")]
    [InlineData("0000000000000000", "0000")]
    [InlineData("0222405343240012", "0012")]
    public void ValidNumberKeepsEveryDigit(string value, string lastFour)
    {
        Assert.True(CardNumber.TryCreate(value, out var cardNumber));

        Assert.Equal(value, cardNumber.Reveal());
        Assert.Equal(lastFour, cardNumber.LastFour);
    }

    [Theory]
    [InlineData("")]
    [InlineData("2222405343248")]
    [InlineData("22224053432488771234")]
    [InlineData("2222 4053 4324 8877")]
    [InlineData("2222-4053-4324-8877")]
    [InlineData("222240534324887a")]
    [InlineData("2222405343248877\n")]
    [InlineData("\u0662222405343248877")]
    public void InvalidNumberIsNotCreated(string value)
    {
        Assert.False(CardNumber.TryCreate(value, out var cardNumber));
        Assert.Null(cardNumber);
    }

    [Theory]
    [InlineData("22224053432488", "**********2488")]
    [InlineData("2222405343248877", "************8877")]
    public void ToStringOnlyShowsTheLastFourDigits(string value, string expected)
    {
        Assert.True(CardNumber.TryCreate(value, out var cardNumber));

        Assert.Equal(expected, cardNumber.ToString());
        Assert.Equal(expected, $"{cardNumber}");
    }
}