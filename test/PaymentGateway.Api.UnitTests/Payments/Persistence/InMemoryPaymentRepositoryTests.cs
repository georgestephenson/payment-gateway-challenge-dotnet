using PaymentGateway.Api.Payments.Domain;
using PaymentGateway.Api.Payments.Persistence;

namespace PaymentGateway.Api.UnitTests.Payments.Persistence;

public class InMemoryPaymentRepositoryTests
{
    private readonly InMemoryPaymentRepository _repository = new();

    [Fact]
    public async Task StoredPaymentCanBeFound()
    {
        var payment = CreatePayment();
        await _repository.AddAsync(CreatePayment());
        await _repository.AddAsync(payment);

        Assert.Same(payment, await _repository.FindAsync(payment.Id));
    }

    [Fact]
    public async Task UnknownPaymentIsNotFound()
    {
        await _repository.AddAsync(CreatePayment());

        Assert.Null(await _repository.FindAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task StoredPaymentIsNeverOverwritten()
    {
        var payment = CreatePayment();
        await _repository.AddAsync(payment);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _repository.AddAsync(payment with { Status = PaymentStatus.Declined }));

        Assert.Same(payment, await _repository.FindAsync(payment.Id));
    }

    private static Payment CreatePayment() =>
        Payment.Create(TestPayments.CreateDetails(), PaymentStatus.Authorized, "abc", DateTimeOffset.UnixEpoch);
}