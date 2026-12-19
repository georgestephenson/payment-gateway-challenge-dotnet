using System.Globalization;

using PaymentGateway.Api.Payments.Domain;

namespace PaymentGateway.Api.UnitTests.Payments.Domain;

public class ExpiryDateTests
{
    [Theory]
    [InlineData(4, 2027, "2027-04-01T00:00:00Z", false)]
    [InlineData(4, 2027, "2027-04-30T23:59:59.9999999Z", false)]
    [InlineData(4, 2027, "2027-05-01T00:00:00Z", true)]
    [InlineData(12, 2026, "2026-12-31T23:59:59.9999999Z", false)]
    [InlineData(12, 2026, "2027-01-01T00:00:00Z", true)]
    [InlineData(1, 2027, "2026-12-31T23:59:59Z", false)]
    [InlineData(12, 9999, "9999-12-31T23:59:59Z", false)]
    public void CardExpiresAtTheEndOfItsExpiryMonth(int month, int year, string now, bool expected)
    {
        var expiry = new ExpiryDate(month, year);

        Assert.Equal(expected, expiry.IsExpiredAt(DateTimeOffset.Parse(now, CultureInfo.InvariantCulture)));
    }

    [Theory]
    [InlineData("2027-05-01T01:00:00+02:00", false)]
    [InlineData("2027-04-30T23:00:00-02:00", true)]
    public void ExpiryIsComparedInUtc(string now, bool expected)
    {
        var expiry = new ExpiryDate(4, 2027);

        Assert.Equal(expected, expiry.IsExpiredAt(DateTimeOffset.Parse(now, CultureInfo.InvariantCulture)));
    }
}