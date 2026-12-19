using System.Security.Cryptography;
using System.Text.Json;

using PaymentGateway.Api.Payments.Contracts;

namespace PaymentGateway.Api.Idempotency;

public static class RequestFingerprint
{
    /// <summary>Identifies a request by its values, so whitespace and property order don't matter.</summary>
    /// <remarks>
    /// Only keep this in memory. Card numbers can be guessed from a plain hash, so a stored fingerprint
    /// would need HMAC with a secret key.
    /// </remarks>
    public static string Compute(ProcessPaymentRequest request) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request)));
}