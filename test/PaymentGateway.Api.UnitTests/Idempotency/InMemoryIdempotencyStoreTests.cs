using Microsoft.Extensions.Time.Testing;

using PaymentGateway.Api.Idempotency;
using PaymentGateway.Api.Payments.Domain;

namespace PaymentGateway.Api.UnitTests.Idempotency;

public class InMemoryIdempotencyStoreTests
{
    private static readonly TimeSpan TimeToLive = TimeSpan.FromHours(72);

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 19, 10, 30, 0, TimeSpan.Zero));
    private readonly InMemoryIdempotencyStore _store;
    private readonly Payment _payment =
        Payment.Create(TestPayments.CreateDetails(), PaymentStatus.Authorized, "abc", DateTimeOffset.UnixEpoch);

    public InMemoryIdempotencyStoreTests()
    {
        _store = new InMemoryIdempotencyStore(_time);
    }

    [Fact]
    public async Task NewKeyStarts() =>
        Assert.IsType<IdempotencyAttempt.Started>(await _store.TryBeginAsync("key", "body"));

    [Fact]
    public async Task KeysAreIndependentAndCaseSensitive()
    {
        await _store.TryBeginAsync("key", "body");

        Assert.IsType<IdempotencyAttempt.Started>(await _store.TryBeginAsync("KEY", "body"));
    }

    [Fact]
    public async Task UnfinishedKeyIsInProgress()
    {
        await _store.TryBeginAsync("key", "body");

        Assert.IsType<IdempotencyAttempt.InProgress>(await _store.TryBeginAsync("key", "body"));
    }

    [Fact]
    public async Task CompletedKeyReturnsItsPayment()
    {
        await _store.TryBeginAsync("key", "body");
        await _store.CompleteAsync("key", _payment);

        var attempt = Assert.IsType<IdempotencyAttempt.Completed>(await _store.TryBeginAsync("key", "body"));
        Assert.Same(_payment, attempt.Payment);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task KeyCannotBeReusedForADifferentBody(bool completed)
    {
        await _store.TryBeginAsync("key", "body");

        if (completed)
        {
            await _store.CompleteAsync("key", _payment);
        }

        Assert.IsType<IdempotencyAttempt.KeyReused>(await _store.TryBeginAsync("key", "other body"));
    }

    [Fact]
    public async Task ReleasedKeyCanBeUsedAgainWithAnyBody()
    {
        await _store.TryBeginAsync("key", "body");
        await _store.ReleaseAsync("key");

        Assert.IsType<IdempotencyAttempt.Started>(await _store.TryBeginAsync("key", "other body"));
    }

    [Fact]
    public async Task CompletedKeyExpiresAfter72Hours()
    {
        await _store.TryBeginAsync("key", "body");
        await _store.CompleteAsync("key", _payment);

        _time.Advance(TimeToLive - TimeSpan.FromTicks(1));
        Assert.IsType<IdempotencyAttempt.Completed>(await _store.TryBeginAsync("key", "body"));

        _time.Advance(TimeSpan.FromTicks(1));
        Assert.IsType<IdempotencyAttempt.Started>(await _store.TryBeginAsync("key", "body"));
    }

    [Fact]
    public async Task KeyInProgressDoesNotExpire()
    {
        await _store.TryBeginAsync("key", "body");

        _time.Advance(TimeToLive * 2);

        Assert.IsType<IdempotencyAttempt.InProgress>(await _store.TryBeginAsync("key", "body"));
    }

    [Fact]
    public async Task ExpiredKeysAreRemovedEvenIfTheyAreNeverUsedAgain()
    {
        for (var i = 0; i < 1000; i++)
        {
            await _store.TryBeginAsync($"key-{i}", "body");
            await _store.CompleteAsync($"key-{i}", _payment);
        }

        Assert.Equal(1000, _store.Count);

        _time.Advance(TimeToLive);
        await _store.TryBeginAsync("new key", "body");

        Assert.Equal(1, _store.Count);
    }

    [Fact]
    public async Task OnlyOneOfManyParallelRequestsStarts()
    {
        var attempts = await Task.WhenAll(Enumerable.Range(0, 1000).Select(_ => Task.Run(BeginAsync)));

        Assert.Single(attempts.OfType<IdempotencyAttempt.Started>());
        Assert.Equal(999, attempts.OfType<IdempotencyAttempt.InProgress>().Count());

        Task<IdempotencyAttempt> BeginAsync() => _store.TryBeginAsync("key", "body");
    }
}