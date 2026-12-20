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

        client.UseSocketsHttpHandler(ConfigureHandler);
        client.AddStandardResilienceHandler().Configure(ConfigureResilience);
        client.ConfigureHttpClient(ConfigureClient);

        return services;
    }

    private static void ConfigureHandler(SocketsHttpHandler handler, IServiceProvider provider)
    {
        // A followed redirect would send card data to an address we didn't choose.
        handler.AllowAutoRedirect = false;

        // Shorter than the attempt timeout, so we can tell when the request was never sent.
        handler.ConnectTimeout = GetOptions(provider).Timeout / 2;
    }

    private static void ConfigureResilience(HttpStandardResilienceOptions resilience, IServiceProvider provider)
    {
        var timeout = GetOptions(provider).Timeout;

        // The bank's POST isn't idempotent, so a retry could charge the customer twice.
        resilience.Retry.DisableForUnsafeHttpMethods();
        resilience.AttemptTimeout.Timeout = timeout;
        resilience.TotalRequestTimeout.Timeout = timeout * 2;
        resilience.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(30) + (timeout * 2);

        // By default a connect timeout doesn't count as a failure, so an unreachable bank wouldn't open the circuit.
        resilience.CircuitBreaker.ShouldHandle = args => ValueTask.FromResult(
            HttpClientResiliencePredicates.IsTransient(args.Outcome)
            || BankSimulatorClient.TimedOutConnecting(args.Outcome.Exception));
    }

    private static void ConfigureClient(IServiceProvider provider, HttpClient client)
    {
        var options = GetOptions(provider);

        // Without the trailing slash, the last part of a path in the URL would be dropped.
        client.BaseAddress = new Uri(options.BaseUrl.TrimEnd('/') + "/");

        // The resilience timeouts stop once the headers arrive. This one also covers a body that stalls.
        client.Timeout = options.Timeout * 3;
    }

    private static BankSimulatorOptions GetOptions(IServiceProvider provider) =>
        provider.GetRequiredService<IOptions<BankSimulatorOptions>>().Value;
}