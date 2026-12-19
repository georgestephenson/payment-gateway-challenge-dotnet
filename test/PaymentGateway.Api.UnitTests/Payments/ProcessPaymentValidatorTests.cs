using Microsoft.Extensions.Time.Testing;

using PaymentGateway.Api.Payments;
using PaymentGateway.Api.Payments.Contracts;
using PaymentGateway.Api.Payments.Domain;

namespace PaymentGateway.Api.UnitTests.Payments;

public class ProcessPaymentValidatorTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 19, 10, 30, 0, TimeSpan.Zero));

    [Fact]
    public void ValidRequestIsParsed()
    {
        var result = Validate(ValidRequest());

        Assert.Empty(result.ErrorCodes);
        Assert.NotNull(result.Details);
        Assert.Equal("2222405343248877", result.Details.CardNumber.Reveal());
        Assert.Equal(new ExpiryDate(4, 2027), result.Details.Expiry);
        Assert.Equal("GBP", result.Details.Currency);
        Assert.Equal(1050, result.Details.Amount);
        Assert.Equal("123", result.Details.Cvv);
    }

    [Fact]
    public void EveryMissingFieldIsReported()
    {
        var result = Validate(new ProcessPaymentRequest());

        Assert.Null(result.Details);
        Assert.Equal(
            [
                "card_number_required",
                "expiry_month_required",
                "expiry_year_required",
                "currency_required",
                "amount_required",
                "cvv_required"
            ],
            result.ErrorCodes);
    }

    [Fact]
    public void EveryInvalidFieldIsReported()
    {
        var result = Validate(new ProcessPaymentRequest
        {
            CardNumber = "1",
            ExpiryMonth = 13,
            ExpiryYear = 99,
            Currency = "JPY",
            Amount = 0,
            Cvv = "1"
        });

        Assert.Null(result.Details);
        Assert.Equal(
            [
                "card_number_invalid",
                "expiry_month_invalid",
                "expiry_year_invalid",
                "currency_not_supported",
                "amount_invalid",
                "cvv_invalid"
            ],
            result.ErrorCodes);
    }

    [Theory]
    [InlineData("22224053432488", null)]
    [InlineData("2222405343248877123", null)]
    [InlineData("0000000000000000", null)]
    [InlineData(null, "card_number_required")]
    [InlineData("", "card_number_required")]
    [InlineData("                ", "card_number_invalid")]
    [InlineData("2222405343248", "card_number_invalid")]
    [InlineData("22224053432488771234", "card_number_invalid")]
    [InlineData("2222 4053 4324 8877", "card_number_invalid")]
    [InlineData("2222405343248877\n", "card_number_invalid")]
    [InlineData("\u0662222405343248877", "card_number_invalid")]
    public void CardNumberIsValidated(string? cardNumber, string? expectedError) =>
        AssertOutcome(ValidRequest() with { CardNumber = cardNumber }, expectedError);

    [Fact]
    public void VeryLongCardNumberIsInvalid() =>
        AssertOutcome(ValidRequest() with { CardNumber = new string('1', 10_000) }, "card_number_invalid");

    [Theory]
    [InlineData(1, null)]
    [InlineData(12, null)]
    [InlineData(null, "expiry_month_required")]
    [InlineData(0, "expiry_month_invalid")]
    [InlineData(13, "expiry_month_invalid")]
    [InlineData(-1, "expiry_month_invalid")]
    [InlineData(int.MaxValue, "expiry_month_invalid")]
    public void ExpiryMonthIsValidated(int? month, string? expectedError) =>
        AssertOutcome(ValidRequest() with { ExpiryMonth = month }, expectedError);

    [Theory]
    [InlineData(2027, null)]
    [InlineData(9999, null)]
    [InlineData(null, "expiry_year_required")]
    [InlineData(0, "expiry_year_invalid")]
    [InlineData(99, "expiry_year_invalid")]
    [InlineData(999, "expiry_year_invalid")]
    [InlineData(1000, "card_expired")]
    [InlineData(10000, "expiry_year_invalid")]
    [InlineData(-2027, "expiry_year_invalid")]
    public void ExpiryYearIsValidated(int? year, string? expectedError) =>
        AssertOutcome(ValidRequest() with { ExpiryYear = year }, expectedError);

    [Theory]
    [InlineData(12, 2026, null)]
    [InlineData(1, 2027, null)]
    [InlineData(12, 9999, null)]
    [InlineData(11, 2026, "card_expired")]
    [InlineData(12, 2025, "card_expired")]
    public void ExpiryIsComparedWithTheCurrentMonth(int month, int year, string? expectedError) =>
        AssertOutcome(ValidRequest() with { ExpiryMonth = month, ExpiryYear = year }, expectedError);

    [Fact]
    public void CardExpiresWhenItsMonthEnds()
    {
        var request = ValidRequest() with { ExpiryMonth = 12, ExpiryYear = 2026 };

        _time.SetUtcNow(new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero).AddTicks(-1));
        AssertOutcome(request, null);

        _time.SetUtcNow(new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero));
        AssertOutcome(request, "card_expired");
    }

    [Theory]
    [InlineData("GBP", null)]
    [InlineData("USD", null)]
    [InlineData("EUR", null)]
    [InlineData(null, "currency_required")]
    [InlineData("", "currency_required")]
    [InlineData("gbp", "currency_not_supported")]
    [InlineData(" GBP", "currency_not_supported")]
    [InlineData("GB", "currency_not_supported")]
    [InlineData("GBPP", "currency_not_supported")]
    [InlineData("JPY", "currency_not_supported")]
    public void CurrencyIsValidated(string? currency, string? expectedError) =>
        AssertOutcome(ValidRequest() with { Currency = currency }, expectedError);

    [Theory]
    [InlineData(1, null)]
    [InlineData(int.MaxValue, null)]
    [InlineData(null, "amount_required")]
    [InlineData(0, "amount_invalid")]
    [InlineData(-1, "amount_invalid")]
    [InlineData(int.MinValue, "amount_invalid")]
    public void AmountIsValidated(int? amount, string? expectedError) =>
        AssertOutcome(ValidRequest() with { Amount = amount }, expectedError);

    [Theory]
    [InlineData("123", null)]
    [InlineData("1234", null)]
    [InlineData("000", null)]
    [InlineData(null, "cvv_required")]
    [InlineData("", "cvv_required")]
    [InlineData("   ", "cvv_invalid")]
    [InlineData("12", "cvv_invalid")]
    [InlineData("12345", "cvv_invalid")]
    [InlineData("12a", "cvv_invalid")]
    [InlineData("123\n", "cvv_invalid")]
    [InlineData("\u0661\u0662\u0663", "cvv_invalid")]
    public void CvvIsValidated(string? cvv, string? expectedError) =>
        AssertOutcome(ValidRequest() with { Cvv = cvv }, expectedError);

    [Fact]
    public void RequestDoesNotPrintTheCardNumberOrCvv() =>
        Assert.Equal(nameof(ProcessPaymentRequest), ValidRequest().ToString());

    private static ProcessPaymentRequest ValidRequest() => new()
    {
        CardNumber = "2222405343248877",
        ExpiryMonth = 4,
        ExpiryYear = 2027,
        Currency = "GBP",
        Amount = 1050,
        Cvv = "123"
    };

    private PaymentValidationResult Validate(ProcessPaymentRequest request) =>
        new ProcessPaymentValidator(_time).Validate(request);

    private void AssertOutcome(ProcessPaymentRequest request, string? expectedError)
    {
        var result = Validate(request);

        Assert.Equal(expectedError is null ? [] : [expectedError], result.ErrorCodes);
        Assert.Equal(expectedError is null, result.Details is not null);
    }
}