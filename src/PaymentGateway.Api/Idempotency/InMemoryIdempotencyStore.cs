using PaymentGateway.Api.Payments.Domain;

namespace PaymentGateway.Api.Idempotency;

/// <summary>
/// One lock guards everything. Each operation takes constant time, so the lock is held far more briefly
/// than the bank call it protects.
/// </summary>
public sealed class InMemoryIdempotencyStore(TimeProvider timeProvider) : IIdempotencyStore
{
    /// <summary>Checkout.com keeps its idempotency keys for the same time.</summary>
    private static readonly TimeSpan TimeToLive = TimeSpan.FromHours(72);

    private readonly Lock _lock = new();
    private readonly Dictionary<string, Entry> _entries = [];

    // Every key lives equally long, so the oldest is always at the front.
    private readonly Queue<(DateTimeOffset ExpiresAt, string Key)> _expiries = [];

    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _entries.Count;
            }
        }
    }

    public Task<IdempotencyAttempt> TryBeginAsync(string key, string fingerprint)
    {
        lock (_lock)
        {
            RemoveExpired();
            return Task.FromResult(Begin(key, fingerprint));
        }
    }

    public Task CompleteAsync(string key, Payment payment)
    {
        lock (_lock)
        {
            _entries[key] = _entries[key] with { Payment = payment };
            _expiries.Enqueue((timeProvider.GetUtcNow() + TimeToLive, key));
        }

        return Task.CompletedTask;
    }

    public Task ReleaseAsync(string key)
    {
        lock (_lock)
        {
            _entries.Remove(key);
        }

        return Task.CompletedTask;
    }

    private IdempotencyAttempt Begin(string key, string fingerprint)
    {
        if (_entries.TryAdd(key, new Entry(fingerprint, null)))
        {
            return new IdempotencyAttempt.Started();
        }

        var existing = _entries[key];

        if (existing.Fingerprint != fingerprint)
        {
            return new IdempotencyAttempt.KeyReused();
        }

        return existing.Payment is null
            ? new IdempotencyAttempt.InProgress()
            : new IdempotencyAttempt.Completed(existing.Payment);
    }

    // Runs on every new request. Waiting for a key to be used again would leak memory, because most never are.
    private void RemoveExpired()
    {
        var now = timeProvider.GetUtcNow();

        while (_expiries.TryPeek(out var oldest) && oldest.ExpiresAt <= now)
        {
            _entries.Remove(oldest.Key);
            _expiries.Dequeue();
        }
    }

    private sealed record Entry(string Fingerprint, Payment? Payment);
}