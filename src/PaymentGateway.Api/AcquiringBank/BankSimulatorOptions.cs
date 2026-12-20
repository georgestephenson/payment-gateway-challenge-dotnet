using System.ComponentModel.DataAnnotations;

namespace PaymentGateway.Api.AcquiringBank;

public sealed class BankSimulatorOptions : IValidatableObject
{
    public const string SectionName = "BankSimulator";

    [Required]
    public string BaseUrl { get; init; } = "";

    /// <summary>How long to wait for the bank to start answering. Connecting may take up to half of it.</summary>
    [Range(typeof(TimeSpan), "00:00:00.100", "00:01:00")]
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(5);

    // [Url] only checks the prefix, so it accepts addresses that can't be used, such as "http://".
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!Uri.TryCreate(BaseUrl, UriKind.Absolute, out var url)
            || url is not { Scheme: "http" or "https", Query: "", Fragment: "" })
        {
            yield return new ValidationResult(
                "BaseUrl must be an absolute http or https URL without a query or fragment.", [nameof(BaseUrl)]);
        }
    }
}