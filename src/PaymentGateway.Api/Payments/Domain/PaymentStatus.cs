using System.Text.Json.Serialization;

namespace PaymentGateway.Api.Payments.Domain;

/// <summary>What the bank decided.</summary>
/// <remarks>A rejected payment never reaches the bank and is never stored, so it isn't a status here.</remarks>
[JsonConverter(typeof(JsonStringEnumConverter<PaymentStatus>))]
public enum PaymentStatus
{
    Authorized,
    Declined
}