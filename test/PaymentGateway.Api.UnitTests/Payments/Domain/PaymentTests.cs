using System.Text.Json;

using PaymentGateway.Api.Payments.Domain;

namespace PaymentGateway.Api.UnitTests.Payments.Domain;

public class PaymentTests
{
    private const string Pan = "2222405343248877";
    private const string Cvv = "987";
    private static readonly DateTimeOffset Now = new(2026, 12, 19, 10, 30, 0, TimeSpan.Zero);

    [Fact]
    public void PaymentIsBuiltFromItsDetails()
    {
        var payment = Payment.Create(CreateDetails(), PaymentStatus.Authorized, "auth-code", Now);

        Assert.Equal(PaymentStatus.Authorized, payment.Status);
        Assert.Equal("8877", payment.CardLastFour);
        Assert.Equal(new ExpiryDate(4, 2027), payment.Expiry);
        Assert.Equal("GBP", payment.Currency);
        Assert.Equal(1050, payment.Amount);
        Assert.Equal("auth-code", payment.AuthorizationCode);
        Assert.Equal(Now, payment.CreatedAt);
    }

    [Fact]
    public void IdsSortByCreationTime()
    {
        var first = Payment.Create(CreateDetails(), PaymentStatus.Authorized, null, Now);
        var second = Payment.Create(CreateDetails(), PaymentStatus.Authorized, null, Now.AddMilliseconds(1));

        Assert.Equal(7, first.Id.Version);
        Assert.True(string.CompareOrdinal(first.Id.ToString(), second.Id.ToString()) < 0);
    }

    [Fact]
    public void PaymentNeverHoldsTheCardNumberOrCvv()
    {
        var payment = Payment.Create(CreateDetails(), PaymentStatus.Declined, null, Now) with { Id = Guid.Empty };

        foreach (var text in new[] { payment.ToString(), JsonSerializer.Serialize(payment) })
        {
            Assert.DoesNotContain(Pan, text);
            Assert.DoesNotContain(Cvv, text);
        }
    }

    [Fact]
    public void DetailsDoNotPrintTheCardNumberOrCvv()
    {
        var text = CreateDetails().ToString();

        Assert.DoesNotContain(Pan, text);
        Assert.DoesNotContain(Cvv, text);
    }

    [Theory]
    [InlineData(PaymentStatus.Authorized, "\"Authorized\"")]
    [InlineData(PaymentStatus.Declined, "\"Declined\"")]
    [InlineData(PaymentStatus.Rejected, "\"Rejected\"")]
    public void StatusIsSerialisedAsText(PaymentStatus status, string expected) =>
        Assert.Equal(expected, JsonSerializer.Serialize(status));

    private static PaymentDetails CreateDetails()
    {
        Assert.True(CardNumber.TryCreate(Pan, out var cardNumber));
        return new PaymentDetails(cardNumber, new ExpiryDate(4, 2027), "GBP", 1050, Cvv);
    }
}