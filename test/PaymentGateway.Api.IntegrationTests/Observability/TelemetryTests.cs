using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;

using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;

using OpenTelemetry;
using OpenTelemetry.Trace;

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
        var spans = new ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == PaymentsTelemetry.Name,
            Sample = (ref _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = spans.Enqueue
        };
        ActivitySource.AddActivityListener(listener);
        _factory.Bank.Returns(BankOutcome.Declined);
        using var client = _factory.CreateClient();
        var traceId = ActivityTraceId.CreateRandom();
        client.DefaultRequestHeaders.Add("traceparent", $"00-{traceId}-00f067aa0ba902b7-01");

        using var response = await client.PostPaymentAsync(PaymentJson.Valid().ToJsonString(), "key");

        // Other tests run at the same time, so find this request's span by its trace id.
        var span = Assert.Single(spans, span => span.TraceId == traceId);
        Assert.Equal("payment.process", span.OperationName);
        Assert.Equal((await response.ReadJsonAsync())["id"]!.GetValue<string>(), $"{span.GetTagItem("payment.id")}");
        Assert.Equal("declined", span.GetTagItem("payment.status"));
        Assert.Equal("GBP", span.GetTagItem("payment.currency"));
        Assert.Equal("new", span.GetTagItem("idempotency.result"));
    }

    [Theory]
    [InlineData("/api/payments/0199c1a5-0000-7000-8000-000000000000", "/api/payments/{id:guid}")]
    [InlineData("/api/payments/not-an-id", "unknown")]
    public async Task RequestSpanHasTheRouteInsteadOfTheUrl(string url, string expected)
    {
        var span = await SendAndGetRequestSpanAsync($"{url}?name=value", traceFlags: "01");

        Assert.Equal(expected, span.GetTagItem("url.path"));
        Assert.Null(span.GetTagItem("url.query"));
    }

    [Fact]
    public async Task RequestIsTracedEvenIfTheCallerDoesNotSampleIt()
    {
        var span = await SendAndGetRequestSpanAsync("/api/payments/not-an-id", traceFlags: "00");

        Assert.True(span.Recorded);
    }

    // Uses the API's own tracing setup. An extra listener would turn on spans that the API itself doesn't record.
    private async Task<Activity> SendAndGetRequestSpanAsync(string url, string traceFlags)
    {
        var spans = new SpanCollector();
        await using var factory = _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(spans))));
        using var client = factory.CreateClient();
        var traceId = ActivityTraceId.CreateRandom();
        client.DefaultRequestHeaders.Add("traceparent", $"00-{traceId}-00f067aa0ba902b7-{traceFlags}");

        using var response = await client.GetAsync(url, TestContext.Current.CancellationToken);

        // The span can end just after the client has the response.
        Assert.True(SpinWait.SpinUntil(() => spans.Ended.Any(IsRequestSpan), TimeSpan.FromSeconds(5)), "No span was recorded.");
        return Assert.Single(spans.Ended, IsRequestSpan);

        bool IsRequestSpan(Activity span) => span.TraceId == traceId && span.Kind == ActivityKind.Server;
    }

    private sealed class SpanCollector : BaseProcessor<Activity>
    {
        public ConcurrentQueue<Activity> Ended { get; } = new();

        public override void OnEnd(Activity data) => Ended.Enqueue(data);
    }
}