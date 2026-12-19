using System.Diagnostics;
using System.Diagnostics.Metrics;

using PaymentGateway.Api.AcquiringBank;
using PaymentGateway.Api.Payments.Domain;

namespace PaymentGateway.Api.Observability;

/// <summary>The gateway's own metrics and spans. Tags only use a fixed set of values, so they can't grow without limit.</summary>
public sealed class PaymentsTelemetry
{
    public const string Name = "PaymentGateway.Api";

    private static readonly ActivitySource Source = new(Name);

    private readonly Counter<long> _payments;
    private readonly Histogram<double> _bankDuration;
    private readonly Counter<long> _idempotency;

    public PaymentsTelemetry(IMeterFactory meterFactory)
    {
        var meter = meterFactory.Create(Name);

        _payments = meter.CreateCounter<long>(
            "payment_gateway.payments.processed", "{payment}", "Payment requests, by what happened to them.");
        _bankDuration = meter.CreateHistogram(
            "payment_gateway.bank.request.duration",
            "s",
            "How long the bank took to answer, by outcome.",
            advice: new InstrumentAdvice<double>
            {
                HistogramBucketBoundaries = [0.005, 0.01, 0.025, 0.05, 0.1, 0.25, 0.5, 1, 2.5, 5, 10]
            });
        _idempotency = meter.CreateCounter<long>(
            "payment_gateway.idempotency.outcomes", "{request}", "Requests with an idempotency key, by result.");
    }

    public static Activity? StartPayment() => Source.StartActivity("payment.process");

    public void PaymentProcessed(Payment payment)
    {
        Activity.Current?.SetTag("payment.id", payment.Id);
        RecordPayment(payment.Status.ToString().ToLowerInvariant(), payment.Currency);
    }

    public void PaymentRejected(string? currency) => RecordPayment("rejected", currency);

    public void PaymentFailed(string currency) => RecordPayment("failed", currency);

    public void BankAnswered(BankOutcome outcome, TimeSpan duration) =>
        _bankDuration.Record(
            duration.TotalSeconds,
            new KeyValuePair<string, object?>("outcome", outcome.ToString().ToLowerInvariant()));

    public void IdempotencyKeyUsed(string result)
    {
        Activity.Current?.SetTag("idempotency.result", result);
        _idempotency.Add(1, new KeyValuePair<string, object?>("result", result));
    }

    private void RecordPayment(string status, string? currency)
    {
        // Callers control this value, so anything off the allow-list shares one tag.
        var currencyTag = currency is not null && SupportedCurrencies.Contains(currency) ? currency : "unsupported";

        Activity.Current?.SetTag("payment.status", status);
        Activity.Current?.SetTag("payment.currency", currencyTag);
        _payments.Add(
            1,
            new KeyValuePair<string, object?>("status", status),
            new KeyValuePair<string, object?>("currency", currencyTag));
    }
}