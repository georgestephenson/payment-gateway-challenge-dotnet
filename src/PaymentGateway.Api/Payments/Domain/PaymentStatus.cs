using System.Text.Json.Serialization;

namespace PaymentGateway.Api.Payments.Domain;

[JsonConverter(typeof(JsonStringEnumConverter<PaymentStatus>))]
public enum PaymentStatus
{
    Authorized,
    Declined,
    Rejected
}