using PaymentGateway.Api.Payments.Domain;

namespace PaymentGateway.Api.Payments;

/// <summary>Holds either the parsed details or every reason the request was rejected.</summary>
public sealed class PaymentValidationResult
{
    private PaymentValidationResult(PaymentDetails? details, IReadOnlyList<string> errorCodes)
    {
        Details = details;
        ErrorCodes = errorCodes;
    }

    public PaymentDetails? Details { get; }

    public IReadOnlyList<string> ErrorCodes { get; }

    public static PaymentValidationResult Valid(PaymentDetails details) => new(details, []);

    public static PaymentValidationResult Invalid(IReadOnlyList<string> errorCodes) => new(null, errorCodes);
}