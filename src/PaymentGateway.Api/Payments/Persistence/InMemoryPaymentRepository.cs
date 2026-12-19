using System.Collections.Concurrent;

using PaymentGateway.Api.Payments.Domain;

namespace PaymentGateway.Api.Payments.Persistence;

/// <summary>Keeps payments until the app restarts. A database would replace this in production.</summary>
public sealed class InMemoryPaymentRepository : IPaymentRepository
{
    private readonly ConcurrentDictionary<Guid, Payment> _payments = new();

    public Task AddAsync(Payment payment)
    {
        if (!_payments.TryAdd(payment.Id, payment))
        {
            throw new InvalidOperationException($"Payment {payment.Id} is already stored.");
        }

        return Task.CompletedTask;
    }

    public Task<Payment?> FindAsync(Guid id) => Task.FromResult(_payments.GetValueOrDefault(id));
}