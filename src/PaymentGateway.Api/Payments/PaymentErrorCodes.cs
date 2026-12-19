namespace PaymentGateway.Api.Payments;

/// <summary>Machine-readable errors, in the style of Checkout.com's <c>error_codes</c>.</summary>
public static class PaymentErrorCodes
{
    public const string CardNumberRequired = "card_number_required";
    public const string CardNumberInvalid = "card_number_invalid";
    public const string ExpiryMonthRequired = "expiry_month_required";
    public const string ExpiryMonthInvalid = "expiry_month_invalid";
    public const string ExpiryYearRequired = "expiry_year_required";
    public const string ExpiryYearInvalid = "expiry_year_invalid";
    public const string CardExpired = "card_expired";
    public const string CurrencyRequired = "currency_required";
    public const string CurrencyNotSupported = "currency_not_supported";
    public const string AmountRequired = "amount_required";
    public const string AmountInvalid = "amount_invalid";
    public const string CvvRequired = "cvv_required";
    public const string CvvInvalid = "cvv_invalid";
    public const string BankUnavailable = "bank_unavailable";
    public const string PaymentOutcomeUnknown = "payment_outcome_unknown";
    public const string IdempotencyKeyInvalid = "idempotency_key_invalid";
    public const string IdempotencyKeyReused = "idempotency_key_reused";
    public const string IdempotencyKeyInProgress = "idempotency_key_in_progress";

    private static readonly Dictionary<string, string> WrongTypeCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["$.card_number"] = CardNumberInvalid,
        ["$.expiry_month"] = ExpiryMonthInvalid,
        ["$.expiry_year"] = ExpiryYearInvalid,
        ["$.currency"] = CurrencyNotSupported,
        ["$.amount"] = AmountInvalid,
        ["$.cvv"] = CvvInvalid
    };

    /// <summary>
    /// The code for a field whose JSON value has the wrong type, such as a number sent as text. Null if the path isn't
    /// one of our fields, for example when a property name can't be decoded.
    /// </summary>
    public static string? ForWrongType(string jsonPath) => WrongTypeCodes.GetValueOrDefault(jsonPath);
}