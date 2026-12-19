using System.Diagnostics.Metrics;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;

using PaymentGateway.Api.AcquiringBank;
using PaymentGateway.Api.Idempotency;
using PaymentGateway.Api.Observability;
using PaymentGateway.Api.Payments;
using PaymentGateway.Api.Payments.Contracts;
using PaymentGateway.Api.Payments.Domain;
using PaymentGateway.Api.Payments.Persistence;

namespace PaymentGateway.Api.UnitTests.Payments;

public sealed class PaymentProcessorTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 19, 10, 30, 0, TimeSpan.Zero);

    private readonly FakeBank _bank = new();
    private readonly FakeRepository _repository = new();
    private readonly FakeTimeProvider _time = new(Now);
    private readonly InMemoryIdempotencyStore _idempotency;
    private readonly FakeLogger<PaymentProcessor> _logger = new();
    private readonly ServiceProvider _services = new ServiceCollection().AddMetrics().BuildServiceProvider();
    private readonly IMeterFactory _meters;

    public PaymentProcessorTests()
    {
        _idempotency = new InMemoryIdempotencyStore(_time);
        _meters = _services.GetRequiredService<IMeterFactory>();
    }

    public void Dispose() => _services.Dispose();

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

    [Theory]
    [InlineData(BankOutcome.Authorized, LogLevel.Information, "authorized")]
    [InlineData(BankOutcome.Declined, LogLevel.Information, "declined")]
    [InlineData(BankOutcome.Unavailable, LogLevel.Warning, "failed")]
    [InlineData(BankOutcome.Rejected, LogLevel.Error, "failed")]
    [InlineData(BankOutcome.Unknown, LogLevel.Error, "failed")]
    public async Task EachBankOutcomeIsLoggedOnceAndCounted(BankOutcome outcome, LogLevel level, string status)
    {
        using var payments = CollectPayments();
        using var bankDuration = new MetricCollector<double>(
            _meters, PaymentsTelemetry.Name, "payment_gateway.bank.request.duration");
        _bank.Result = new BankAuthorizationResult(outcome);
        _bank.Delay = () => _time.Advance(TimeSpan.FromMilliseconds(250));

        await ProcessAsync(ValidRequest());

        Assert.Equal(level, Assert.Single(_logger.Collector.GetSnapshot()).Level);

        var counted = Assert.Single(payments.GetMeasurementSnapshot());
        Assert.Equal(1, counted.Value);
        Assert.Equal(status, counted.Tags["status"]);
        Assert.Equal("GBP", counted.Tags["currency"]);

        var timed = Assert.Single(bankDuration.GetMeasurementSnapshot());
        Assert.Equal(0.25, timed.Value);
        Assert.Equal(outcome.ToString(), (string?)timed.Tags["outcome"], ignoreCase: true);
    }

    [Fact]
    public async Task ProcessedPaymentLogHasTheFieldsNeededToInvestigateIt()
    {
        var created = Assert.IsType<ProcessPaymentResult.Created>(await ProcessAsync(ValidRequest()));

        var log = Assert.Single(_logger.Collector.GetSnapshot());
        Assert.Equal(created.Payment.Id.ToString(), log.GetStructuredStateValue("PaymentId"));
        Assert.Equal("Authorized", log.GetStructuredStateValue("Status"));
        Assert.Equal("GBP", log.GetStructuredStateValue("Currency"));
        Assert.Equal("1050", log.GetStructuredStateValue("Amount"));
        Assert.Equal("0", log.GetStructuredStateValue("BankDurationMs"));
    }

    [Theory]
    [InlineData("USD", "USD")]
    [InlineData("made-up", "unsupported")]
    [InlineData(null, "unsupported")]
    public async Task RejectionIsCountedWithoutTrustingTheCurrency(string? currency, string expectedTag)
    {
        using var payments = CollectPayments();

        await ProcessAsync(ValidRequest() with { Currency = currency, Amount = 0 });

        var counted = Assert.Single(payments.GetMeasurementSnapshot());
        Assert.Equal("rejected", counted.Tags["status"]);
        Assert.Equal(expectedTag, counted.Tags["currency"]);

        var log = Assert.Single(_logger.Collector.GetSnapshot());
        Assert.Equal(LogLevel.Information, log.Level);
        Assert.Contains("amount_invalid", log.Message);
        Assert.DoesNotContain("made-up", log.Message);
    }

    [Fact]
    public async Task EachIdempotencyResultIsLoggedAndCounted()
    {
        using var results = new MetricCollector<long>(
            _meters, PaymentsTelemetry.Name, "payment_gateway.idempotency.outcomes");
        using var payments = CollectPayments();
        await _idempotency.TryBeginAsync("busy", RequestFingerprint.Compute(ValidRequest()));

        await ProcessAsync(ValidRequest());
        await ProcessAsync(ValidRequest(), "key");
        await ProcessAsync(ValidRequest(), "key");
        await ProcessAsync(ValidRequest() with { Amount = 1 }, "key");
        await ProcessAsync(ValidRequest(), "busy");

        Assert.Equal(
            ["new", "replayed", "mismatch", "conflict"],
            results.GetMeasurementSnapshot().Select(measurement => measurement.Tags["result"]));
        Assert.Equal(
            [LogLevel.Information, LogLevel.Information, LogLevel.Information, LogLevel.Warning, LogLevel.Warning],
            _logger.Collector.GetSnapshot().Select(log => log.Level));
        Assert.Equal(2, payments.GetMeasurementSnapshot().Count);
    }

    private MetricCollector<long> CollectPayments() =>
        new(_meters, PaymentsTelemetry.Name, "payment_gateway.payments.processed");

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
        new PaymentProcessor(
            new ProcessPaymentValidator(_time),
            _bank,
            _repository,
            _idempotency,
            new PaymentsTelemetry(_meters),
            _time,
            _logger).ProcessAsync(request, idempotencyKey);

    private sealed class FakeBank : IAcquiringBank
    {
        public BankAuthorizationResult Result { get; set; } = new(BankOutcome.Authorized, "abc");

        public Exception? Failure { get; set; }

        public Action Delay { get; set; } = () => { };

        public List<PaymentDetails> Received { get; } = [];

        public Task<BankAuthorizationResult> AuthorizeAsync(PaymentDetails payment)
        {
            Received.Add(payment);
            Delay();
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