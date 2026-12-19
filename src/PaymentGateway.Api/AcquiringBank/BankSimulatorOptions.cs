using System.ComponentModel.DataAnnotations;

namespace PaymentGateway.Api.AcquiringBank;

public sealed class BankSimulatorOptions
{
    public const string SectionName = "BankSimulator";

    [Required]
    [Url]
    public string BaseUrl { get; init; } = "";

    /// <summary>How long to wait for the bank to start answering.</summary>
    [Range(typeof(TimeSpan), "00:00:00.100", "00:01:00")]
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(5);
}