using PaymentGateway.Api.Payments.Domain;

namespace PaymentGateway.Api.Payments.Persistence;

public interface IPaymentRepository
{
    Task AddAsync(Payment payment);

    Task<Payment?> FindAsync(Guid id);
}