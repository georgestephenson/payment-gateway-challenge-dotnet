using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace PaymentGateway.Api.Observability;

public static class ObservabilityRegistration
{
    public static IServiceCollection AddObservability(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<PaymentsTelemetry>();

        var openTelemetry = services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService("payment-gateway"))
            .WithMetrics(metrics => metrics
                .AddMeter(
                    PaymentsTelemetry.Name,
                    "Microsoft.AspNetCore.Hosting",
                    "System.Net.Http",
                    "System.Runtime",
                    "Polly")
                .SetExemplarFilter(ExemplarFilterType.TraceBased))
            .WithTracing(tracing => tracing
                .AddSource(PaymentsTelemetry.Name)
                .AddAspNetCoreInstrumentation(options => options.Filter = IsNotHealthCheck)
                .AddHttpClientInstrumentation())
            .WithLogging();

        // Nothing is sent anywhere unless a collector is configured, so running locally needs no setup.
        if (!string.IsNullOrEmpty(configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
        {
            openTelemetry.UseOtlpExporter();
        }

        return services;
    }

    private static bool IsNotHealthCheck(HttpContext context) => !context.Request.Path.StartsWithSegments("/health");
}