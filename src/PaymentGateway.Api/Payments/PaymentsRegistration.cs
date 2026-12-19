using PaymentGateway.Api.Payments.Persistence;

namespace PaymentGateway.Api.Payments;

public static class PaymentsRegistration
{
    public static IServiceCollection AddPayments(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<ProcessPaymentValidator>();
        services.AddSingleton<IPaymentRepository, InMemoryPaymentRepository>();
        services.AddScoped<PaymentProcessor>();
        return services;
    }
}