using PaymentGateway.Api.Payments.Domain;

namespace PaymentGateway.Api.Idempotency;

/// <summary>What the store knows about an idempotency key when a request arrives.</summary>
public abstract record IdempotencyAttempt
{
    private IdempotencyAttempt()
    {
    }

    /// <summary>The key is new and now belongs to this request, which must complete or release it.</summary>
    public sealed record Started : IdempotencyAttempt;

    /// <summary>Another request with this key is still being processed.</summary>
    public sealed record InProgress : IdempotencyAttempt;

    /// <summary>The key was already used for a different request body.</summary>
    public sealed record KeyReused : IdempotencyAttempt;

    /// <summary>The key already created this payment.</summary>
    public sealed record Completed(Payment Payment) : IdempotencyAttempt;
}