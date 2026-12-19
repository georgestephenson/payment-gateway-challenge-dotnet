using PaymentGateway.Api.Payments.Domain;

namespace PaymentGateway.Api.Idempotency;

public interface IIdempotencyStore
{
    /// <summary>Claims a key. Only one caller can get <see cref="IdempotencyAttempt.Started"/>.</summary>
    Task<IdempotencyAttempt> TryBeginAsync(string key, string fingerprint);

    /// <summary>Remembers the payment a key created, so a retry returns it.</summary>
    Task CompleteAsync(string key, Payment payment);

    /// <summary>Gives up a key that created no payment, so the merchant can try again.</summary>
    Task ReleaseAsync(string key);
}