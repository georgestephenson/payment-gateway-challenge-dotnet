using System.Diagnostics;
using System.Diagnostics.Metrics;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;

using PaymentGateway.Api.AcquiringBank;
using PaymentGateway.Api.IntegrationTests.Payments;
using PaymentGateway.Api.Observability;

namespace PaymentGateway.Api.IntegrationTests.Observability;

public sealed class TelemetryTests : IDisposable
{
    private readonly GatewayFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task FieldOfTheWrongTypeIsCountedAsARejection()
    {
        using var client = _factory.CreateClient();
        using var payments = new MetricCollector<long>(
            _factory.Services.GetRequiredService<IMeterFactory>(),
            PaymentsTelemetry.Name,
            "payment_gateway.payments.processed");

        using var wrongType = await client.PostPaymentAsync(PaymentJson.With("amount", "\"100\""));
        using var brokenJson = await client.PostPaymentAsync("{");

        var counted = Assert.Single(payments.GetMeasurementSnapshot());
        Assert.Equal("rejected", counted.Tags["status"]);
        Assert.Equal("unsupported", counted.Tags["currency"]);
    }

    [Fact]
    public async Task PaymentSpanDescribesTheOutcome()
    {
        var spans = new List<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == PaymentsTelemetry.Name,
            Sample = (ref _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = span =>
            {
                lock (spans)
                {
                    spans.Add(span);
                }
            }
        };
        ActivitySource.AddActivityListener(listener);
        _factory.Bank.Returns(BankOutcome.Declined);
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("traceparent", "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01");

        using var response = await client.PostPaymentAsync(PaymentJson.Valid().ToJsonString(), "key");

        // Other tests run at the same time, so find this request's span by its trace id.
        var span = Assert.Single(spans, span => span.TraceId.ToString() == "4bf92f3577b34da6a3ce929d0e0e4736");
        Assert.Equal("payment.process", span.OperationName);
        Assert.Equal((await response.ReadJsonAsync())["id"]!.GetValue<string>(), $"{span.GetTagItem("payment.id")}");
        Assert.Equal("declined", span.GetTagItem("payment.status"));
        Assert.Equal("GBP", span.GetTagItem("payment.currency"));
        Assert.Equal("new", span.GetTagItem("idempotency.result"));
    }
}