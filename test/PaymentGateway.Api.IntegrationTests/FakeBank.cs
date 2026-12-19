using System.Collections.Concurrent;

using PaymentGateway.Api.AcquiringBank;
using PaymentGateway.Api.Payments.Domain;

namespace PaymentGateway.Api.IntegrationTests;

internal sealed class FakeBank : IAcquiringBank
{
    public ConcurrentQueue<PaymentDetails> Received { get; } = [];

    public Func<Task<BankAuthorizationResult>> Respond { get; set; } =
        () => Task.FromResult(new BankAuthorizationResult(BankOutcome.Authorized, "bank-code"));

    public void Returns(BankOutcome outcome) => Respond = () => Task.FromResult(new BankAuthorizationResult(outcome));

    public Task<BankAuthorizationResult> AuthorizeAsync(PaymentDetails payment)
    {
        Received.Enqueue(payment);
        return Respond();
    }
}