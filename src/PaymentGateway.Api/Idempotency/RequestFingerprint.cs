using System.Security.Cryptography;
using System.Text.Json;

using PaymentGateway.Api.Payments.Contracts;

namespace PaymentGateway.Api.Idempotency;

public static class RequestFingerprint
{
    /// <summary>Identifies a request by its values, so whitespace and property order don't matter.</summary>
    /// <remarks>
    /// The CVV is left out, because it must not be kept after authorisation and could be guessed from a hash.
    /// Only keep this in memory. Card numbers can be guessed from a plain hash too, so a stored fingerprint
    /// would need HMAC with a secret key.
    /// </remarks>
    public static string Compute(ProcessPaymentRequest request) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request with { Cvv = null })));
}