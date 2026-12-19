using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;

namespace PaymentGateway.Api.AcquiringBank;

public static class AcquiringBankRegistration
{
    public static IServiceCollection AddAcquiringBank(this IServiceCollection services)
    {
        services.AddOptions<BankSimulatorOptions>()
            .BindConfiguration(BankSimulatorOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        var client = services.AddHttpClient<IAcquiringBank, BankSimulatorClient>();

        // A followed redirect would send card data to an address we didn't choose.
        client.UseSocketsHttpHandler((handler, _) => handler.AllowAutoRedirect = false);
        client.AddStandardResilienceHandler().Configure(ConfigureResilience);
        client.ConfigureHttpClient(ConfigureClient);

        return services;
    }

    private static void ConfigureResilience(HttpStandardResilienceOptions resilience, IServiceProvider provider)
    {
        var timeout = GetOptions(provider).Timeout;

        // The bank's POST isn't idempotent, so a retry could charge the customer twice.
        resilience.Retry.DisableForUnsafeHttpMethods();
        resilience.AttemptTimeout.Timeout = timeout;
        resilience.TotalRequestTimeout.Timeout = timeout * 2;
        resilience.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(30) + (timeout * 2);
    }

    private static void ConfigureClient(IServiceProvider provider, HttpClient client)
    {
        var options = GetOptions(provider);

        client.BaseAddress = new Uri(options.BaseUrl);

        // The resilience timeouts stop once the headers arrive. This one also covers a body that stalls.
        client.Timeout = options.Timeout * 3;
    }

    private static BankSimulatorOptions GetOptions(IServiceProvider provider) =>
        provider.GetRequiredService<IOptions<BankSimulatorOptions>>().Value;
}