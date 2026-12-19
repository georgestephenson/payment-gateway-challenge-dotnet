using PaymentGateway.Api.Payments.Contracts;
using PaymentGateway.Api.Payments.Domain;

namespace PaymentGateway.Api.Payments;

/// <summary>Checks every rule, so a merchant sees all the problems at once.</summary>
public sealed class ProcessPaymentValidator(TimeProvider timeProvider)
{
    public PaymentValidationResult Validate(ProcessPaymentRequest request)
    {
        List<string> errors = [];

        var cardNumber = ParseCardNumber(request.CardNumber, errors);
        var expiry = ParseExpiry(request.ExpiryMonth, request.ExpiryYear, errors);
        var currency = ParseCurrency(request.Currency, errors);
        var amount = ParseInteger(
            request.Amount, 1, int.MaxValue, PaymentErrorCodes.AmountRequired, PaymentErrorCodes.AmountInvalid, errors);
        var cvv = ParseCvv(request.Cvv, errors);

        // Each parser returns null exactly when it adds an error.
        return cardNumber is null || expiry is null || currency is null || amount is null || cvv is null
            ? PaymentValidationResult.Invalid(errors)
            : PaymentValidationResult.Valid(
                new PaymentDetails(cardNumber, expiry.Value, currency, amount.Value, cvv));
    }

    private static CardNumber? ParseCardNumber(string? value, List<string> errors)
    {
        if (string.IsNullOrEmpty(value))
        {
            errors.Add(PaymentErrorCodes.CardNumberRequired);
            return null;
        }

        if (!CardNumber.TryCreate(value, out var cardNumber))
        {
            errors.Add(PaymentErrorCodes.CardNumberInvalid);
        }

        return cardNumber;
    }

    private ExpiryDate? ParseExpiry(int? monthValue, int? yearValue, List<string> errors)
    {
        var month = ParseInteger(
            monthValue, 1, 12, PaymentErrorCodes.ExpiryMonthRequired, PaymentErrorCodes.ExpiryMonthInvalid, errors);
        var year = ParseInteger(
            yearValue, 1000, 9999, PaymentErrorCodes.ExpiryYearRequired, PaymentErrorCodes.ExpiryYearInvalid, errors);

        if (month is null || year is null)
        {
            return null;
        }

        var expiry = new ExpiryDate(month.Value, year.Value);

        if (expiry.IsExpiredAt(timeProvider.GetUtcNow()))
        {
            errors.Add(PaymentErrorCodes.CardExpired);
            return null;
        }

        return expiry;
    }

    private static string? ParseCurrency(string? value, List<string> errors)
    {
        if (string.IsNullOrEmpty(value))
        {
            errors.Add(PaymentErrorCodes.CurrencyRequired);
            return null;
        }

        if (!SupportedCurrencies.Contains(value))
        {
            errors.Add(PaymentErrorCodes.CurrencyNotSupported);
            return null;
        }

        return value;
    }

    private static string? ParseCvv(string? value, List<string> errors)
    {
        if (string.IsNullOrEmpty(value))
        {
            errors.Add(PaymentErrorCodes.CvvRequired);
            return null;
        }

        if (!AsciiDigits.IsMatch(value, 3, 4))
        {
            errors.Add(PaymentErrorCodes.CvvInvalid);
            return null;
        }

        return value;
    }

    private static int? ParseInteger(
        int? value, int min, int max, string requiredCode, string invalidCode, List<string> errors)
    {
        if (value is null)
        {
            errors.Add(requiredCode);
            return null;
        }

        if (value < min || value > max)
        {
            errors.Add(invalidCode);
            return null;
        }

        return value;
    }
}