using Microsoft.Extensions.Time.Testing;

using PaymentGateway.Api.AcquiringBank;
using PaymentGateway.Api.Idempotency;
using PaymentGateway.Api.Payments;
using PaymentGateway.Api.Payments.Contracts;
using PaymentGateway.Api.Payments.Domain;
using PaymentGateway.Api.Payments.Persistence;

namespace PaymentGateway.Api.UnitTests.Payments;

public class PaymentProcessorTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 19, 10, 30, 0, TimeSpan.Zero);

    private readonly FakeBank _bank = new();
    private readonly FakeRepository _repository = new();
    private readonly FakeTimeProvider _time = new(Now);
    private readonly InMemoryIdempotencyStore _idempotency;

    public PaymentProcessorTests()
    {
        _idempotency = new InMemoryIdempotencyStore(_time);
    }

    [Theory]
    [InlineData(BankOutcome.Authorized, "abc", PaymentStatus.Authorized)]
    [InlineData(BankOutcome.Declined, null, PaymentStatus.Declined)]
    public async Task AnsweredPaymentIsStoredAndReturned(BankOutcome outcome, string? code, PaymentStatus expected)
    {
        _bank.Result = new BankAuthorizationResult(outcome, code);

        var result = await ProcessAsync(ValidRequest());

        var created = Assert.IsType<ProcessPaymentResult.Created>(result);
        Assert.Same(Assert.Single(_repository.Saved), created.Payment);
        Assert.Equal(expected, created.Payment.Status);
        Assert.Equal(code, created.Payment.AuthorizationCode);
        Assert.Equal("8877", created.Payment.CardLastFour);
        Assert.Equal(Now, created.Payment.CreatedAt);
    }

    [Fact]
    public async Task BankReceivesTheRequestedPayment()
    {
        await ProcessAsync(ValidRequest());

        var sent = Assert.Single(_bank.Received);
        Assert.Equal(TestPayments.Pan, sent.CardNumber.Reveal());
        Assert.Equal(new ExpiryDate(4, 2027), sent.Expiry);
        Assert.Equal("GBP", sent.Currency);
        Assert.Equal(1050, sent.Amount);
        Assert.Equal(TestPayments.Cvv, sent.Cvv);
    }

    [Fact]
    public async Task InvalidRequestNeverReachesTheBank()
    {
        var result = await ProcessAsync(ValidRequest() with { Amount = 0, Cvv = null });

        var rejected = Assert.IsType<ProcessPaymentResult.Rejected>(result);
        Assert.Equal(["amount_invalid", "cvv_required"], rejected.ErrorCodes);
        Assert.Empty(_bank.Received);
        Assert.Empty(_repository.Saved);
    }

    [Theory]
    [InlineData(BankOutcome.Unavailable, typeof(ProcessPaymentResult.NotProcessed))]
    [InlineData(BankOutcome.Rejected, typeof(ProcessPaymentResult.NotProcessed))]
    [InlineData(BankOutcome.Unknown, typeof(ProcessPaymentResult.OutcomeUnknown))]
    public async Task PaymentWithoutAnAnswerIsNotStored(BankOutcome outcome, Type expected)
    {
        _bank.Result = new BankAuthorizationResult(outcome);

        Assert.IsType(expected, await ProcessAsync(ValidRequest()));
        Assert.Empty(_repository.Saved);
    }

    [Fact]
    public async Task RepeatedKeyReturnsTheFirstPaymentWithoutCallingTheBankAgain()
    {
        var first = Assert.IsType<ProcessPaymentResult.Created>(await ProcessAsync(ValidRequest(), "key"));

        var second = Assert.IsType<ProcessPaymentResult.Replayed>(await ProcessAsync(ValidRequest(), "key"));

        Assert.Same(first.Payment, second.Payment);
        Assert.Single(_bank.Received);
        Assert.Single(_repository.Saved);
    }

    [Fact]
    public async Task RequestsWithoutAKeyAreAlwaysNewPayments()
    {
        await ProcessAsync(ValidRequest());
        await ProcessAsync(ValidRequest());

        Assert.Equal(2, _bank.Received.Count);
    }

    [Fact]
    public async Task ReplayStillWorksAfterTheCardExpires()
    {
        _time.SetUtcNow(new DateTimeOffset(2027, 4, 30, 23, 0, 0, TimeSpan.Zero));
        await ProcessAsync(ValidRequest(), "key");

        _time.SetUtcNow(new DateTimeOffset(2027, 5, 1, 0, 0, 0, TimeSpan.Zero));

        Assert.IsType<ProcessPaymentResult.Replayed>(await ProcessAsync(ValidRequest(), "key"));
    }

    [Fact]
    public async Task KeyCannotBeReusedForADifferentPayment()
    {
        await ProcessAsync(ValidRequest(), "key");

        Assert.IsType<ProcessPaymentResult.KeyReused>(await ProcessAsync(ValidRequest() with { Amount = 1 }, "key"));
        Assert.Single(_bank.Received);
    }

    [Theory]
    [InlineData(BankOutcome.Unavailable)]
    [InlineData(BankOutcome.Rejected)]
    [InlineData(BankOutcome.Unknown)]
    public async Task KeyCanBeRetriedWhenNoPaymentWasCreated(BankOutcome outcome)
    {
        _bank.Result = new BankAuthorizationResult(outcome);
        await ProcessAsync(ValidRequest(), "key");

        _bank.Result = new BankAuthorizationResult(BankOutcome.Authorized, "abc");

        Assert.IsType<ProcessPaymentResult.Created>(await ProcessAsync(ValidRequest(), "key"));
    }

    [Fact]
    public async Task KeyCanBeRetriedAfterARejection()
    {
        Assert.IsType<ProcessPaymentResult.Rejected>(await ProcessAsync(ValidRequest() with { Amount = 0 }, "key"));

        Assert.IsType<ProcessPaymentResult.Created>(await ProcessAsync(ValidRequest(), "key"));
    }

    [Fact]
    public async Task KeyCanBeRetriedAfterAnUnexpectedError()
    {
        _bank.Failure = new InvalidOperationException();
        await Assert.ThrowsAsync<InvalidOperationException>(() => ProcessAsync(ValidRequest(), "key"));

        _bank.Failure = null;

        Assert.IsType<ProcessPaymentResult.Created>(await ProcessAsync(ValidRequest(), "key"));
    }

    private static ProcessPaymentRequest ValidRequest() => new()
    {
        CardNumber = TestPayments.Pan,
        ExpiryMonth = 4,
        ExpiryYear = 2027,
        Currency = "GBP",
        Amount = 1050,
        Cvv = TestPayments.Cvv
    };

    private Task<ProcessPaymentResult> ProcessAsync(ProcessPaymentRequest request, string? idempotencyKey = null) =>
        new PaymentProcessor(new ProcessPaymentValidator(_time), _bank, _repository, _idempotency, _time)
            .ProcessAsync(request, idempotencyKey);

    private sealed class FakeBank : IAcquiringBank
    {
        public BankAuthorizationResult Result { get; set; } = new(BankOutcome.Authorized, "abc");

        public Exception? Failure { get; set; }

        public List<PaymentDetails> Received { get; } = [];

        public Task<BankAuthorizationResult> AuthorizeAsync(PaymentDetails payment)
        {
            Received.Add(payment);
            return Failure is null ? Task.FromResult(Result) : Task.FromException<BankAuthorizationResult>(Failure);
        }
    }

    private sealed class FakeRepository : IPaymentRepository
    {
        public List<Payment> Saved { get; } = [];

        public Task AddAsync(Payment payment)
        {
            Saved.Add(payment);
            return Task.CompletedTask;
        }

        public Task<Payment?> FindAsync(Guid id) => throw new NotSupportedException();
    }
}