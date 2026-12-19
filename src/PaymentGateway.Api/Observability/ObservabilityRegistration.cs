using System.Diagnostics;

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
                // The default follows the caller's traceparent, so a merchant could turn off tracing for their payments.
                .SetSampler<AlwaysOnSampler>()
                .AddSource(PaymentsTelemetry.Name)
                .AddAspNetCoreInstrumentation(options =>
                {
                    options.Filter = IsNotHealthCheck;
                    options.EnrichWithHttpResponse = (span, _) => RemoveUrl(span);
                })
                .AddHttpClientInstrumentation())
            .WithLogging(configureBuilder: null, options => options.IncludeFormattedMessage = true);

        // Nothing is sent anywhere unless a collector is configured, so running locally needs no setup.
        if (!string.IsNullOrEmpty(configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
        {
            openTelemetry.UseOtlpExporter();
        }

        return services;
    }

    // Callers control the URL, so it could contain a card number. The route is safe, because it comes from our code.
    private static void RemoveUrl(Activity span)
    {
        span.SetTag("url.path", span.GetTagItem("http.route") ?? "unknown");
        span.SetTag("url.query", null);
    }

    private static bool IsNotHealthCheck(HttpContext context) => !context.Request.Path.StartsWithSegments("/health");
}