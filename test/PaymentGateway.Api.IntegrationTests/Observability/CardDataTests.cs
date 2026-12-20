using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

using PaymentGateway.Api.IntegrationTests.AcquiringBank;
using PaymentGateway.Api.IntegrationTests.Payments;

namespace PaymentGateway.Api.IntegrationTests.Observability;

/// <summary>
/// Card numbers and CVVs must never reach logs, traces or exported telemetry. Never weaken or skip these tests.
/// They use the real bank client and turn on every log level, including the framework's own logs.
/// </summary>
public partial class CardDataTests
{
    private const string Pan = "2222405343248877";
    private const string Cvv = "9876";

    private static readonly int[] BankStatuses = [200, 400, 500, 503];

    private static readonly string[] RequestBodies =
    [
        Body(),
        Body(cvv: "\"9876x\""),
        Body(pan: $"\"{Pan}{Pan}\""),
        Body(amount: "\"text\""),
        Body(pan: Pan),
        Body(cvv: Cvv),
        $"{Body()[..^1]},",
        $"{{\"card_number\":{Pan}x}}",
        $"{{\"card_number\":\"{Pan}\",\"card_number\":\"{Pan}\"}}"
    ];

    [Fact]
    public async Task CardDataNeverReachesLogsOrTraces()
    {
        await using var bank = await StartBankAsync();
        await using var factory = CreateFactory(bank.BaseUrl);
        var spans = new ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = _ => true,
            Sample = (ref _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = spans.Enqueue
        };
        ActivitySource.AddActivityListener(listener);

        await SendEveryKindOfRequestAsync(factory);

        var logs = factory.Services.GetFakeLogCollector().GetSnapshot();
        Assert.Contains(logs, log => log.Message.StartsWith("Payment processed", StringComparison.Ordinal));
        Assert.Contains(logs, log => log.Category!.StartsWith("System.Net.Http", StringComparison.Ordinal));
        Assert.All(logs, log => AssertNoCardData(Describe(log)));

        Assert.Contains(spans, span => span.OperationName == "payment.process");
        Assert.All(spans, span => AssertNoCardData(Describe(span)));
    }

    private static readonly string[] UrlsWithACardNumber =
    [
        $"/api/payments/{Pan}",
        $"/api/payments?card_number={Pan}",
        $"/api/payments?{Pan}",
        $"/{Pan}"
    ];

    [Fact]
    public async Task CardDataNeverReachesExportedTelemetry()
    {
        var exported = await ExportAsync(everyLogLevel: true, SendEveryKindOfRequestAsync);

        Assert.Contains(exported, item => item.Path == "/v1/traces" && item.Body.Contains("payment.process"));
        Assert.Contains(
            exported, item => item.Path == "/v1/metrics" && item.Body.Contains("payment_gateway.payments.processed"));
        Assert.Contains(exported, item => item.Path == "/v1/logs" && item.Body.Contains("Payment processed"));
        Assert.All(exported, item =>
        {
            AssertNoCardData(item.Body);

            // The export format is binary and puts a text's length in front of it. Ordinal, because the default
            // comparison ignores that control character and would match the same digits inside a longer number.
            Assert.DoesNotContain($"{(char)Cvv.Length}{Cvv}", item.Body, StringComparison.Ordinal);
        });
    }

    // Uses the configured log levels, because the framework logs every URL below Warning.
    [Fact]
    public async Task CardNumberInTheUrlNeverReachesExportedTelemetry()
    {
        var exported = await ExportAsync(everyLogLevel: false, async factory =>
        {
            using var client = factory.CreateClient();

            foreach (var url in UrlsWithACardNumber)
            {
                using var read = await client.GetAsync(url, TestContext.Current.CancellationToken);
                using var created = await client.PostAsync(url, content: null, TestContext.Current.CancellationToken);
                AssertNoCardData(await read.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
                AssertNoCardData(await created.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
            }
        });

        Assert.Contains(exported, item => item.Path == "/v1/traces" && item.Body.Contains("url.path"));
        Assert.All(exported, item => AssertNoCardData(item.Body));
    }

    private static async Task<IReadOnlyCollection<(string Path, string Body)>> ExportAsync(
        bool everyLogLevel, Func<WebApplicationFactory<Program>, Task> sendRequestsAsync)
    {
        var exported = new ConcurrentQueue<(string Path, string Body)>();
        await using var collector = await BankServer.StartAsync(async context =>
        {
            using var reader = new StreamReader(context.Request.Body, Encoding.Latin1);
            exported.Enqueue((context.Request.Path, await reader.ReadToEndAsync(context.RequestAborted)));
        });
        await using var bank = await StartBankAsync();

        await using (var factory = CreateFactory(bank.BaseUrl, collector.BaseUrl, everyLogLevel))
        {
            await sendRequestsAsync(factory);
            Assert.True(factory.Services.GetRequiredService<TracerProvider>().ForceFlush(10_000));
            Assert.True(factory.Services.GetRequiredService<MeterProvider>().ForceFlush(10_000));
            Assert.True(factory.Services.GetRequiredService<LoggerProvider>().ForceFlush(10_000));
        }

        return exported;
    }

    private static async Task SendEveryKindOfRequestAsync(WebApplicationFactory<Program> factory)
    {
        using var client = factory.CreateClient();

        foreach (var body in RequestBodies)
        {
            using var response = await client.PostPaymentAsync(body);
            AssertNoCardData(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }

        // Replayed, reused, declined, unavailable, refused and unknown.
        using var first = await client.PostPaymentAsync(Body(), "key");
        using var replayed = await client.PostPaymentAsync(Body(), "key");
        using var reused = await client.PostPaymentAsync(Body(amount: "1"), "key");
        using var declined = await client.PostPaymentAsync(Body(amount: "200"));
        using var unavailable = await client.PostPaymentAsync(Body(amount: "503"));
        using var refused = await client.PostPaymentAsync(Body(amount: "400"));
        using var unknown = await client.PostPaymentAsync(Body(amount: "500"));

        Assert.Equal(
            [
                HttpStatusCode.Created,
                HttpStatusCode.Created,
                HttpStatusCode.UnprocessableEntity,
                HttpStatusCode.Created,
                HttpStatusCode.BadGateway,
                HttpStatusCode.BadGateway,
                HttpStatusCode.GatewayTimeout
            ],
            new[] { first, replayed, reused, declined, unavailable, refused, unknown }.Select(r => r.StatusCode));
    }

    // The amount picks the bank's answer. The response repeats the card data, as a careless bank might.
    private static Task<BankServer> StartBankAsync() => BankServer.StartAsync(async context =>
    {
        using var reader = new StreamReader(context.Request.Body);
        var request = await reader.ReadToEndAsync(context.RequestAborted);
        var status = BankStatuses.FirstOrDefault(code => request.Contains($"\"amount\":{code},"));

        context.Response.StatusCode = status == 0 ? StatusCodes.Status200OK : status;
        await context.Response.WriteAsync(
            $$"""{"authorized":{{(status == 0 ? "true" : "false")}},"echo":{{request}}}""", context.RequestAborted);
    });

    private static WebApplicationFactory<Program> CreateFactory(
        string bankUrl, string collectorUrl = "", bool everyLogLevel = true)
    {
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder
            .UseSetting("BankSimulator:BaseUrl", bankUrl)
            .UseSetting("OTEL_EXPORTER_OTLP_ENDPOINT", collectorUrl)
            .UseSetting("OTEL_EXPORTER_OTLP_PROTOCOL", "http/protobuf")
            .ConfigureTestServices(services => services
                .AddLogging(logging => logging.AddFakeLogging())
                .Configure<LoggerFilterOptions>(options =>
                {
                    if (everyLogLevel)
                    {
                        options.MinLevel = LogLevel.Trace;
                        options.Rules.Clear();
                    }
                })));
        factory.ClientOptions.BaseAddress = new Uri("https://gateway.example");
        return factory;
    }

    private static string Body(string pan = $"\"{Pan}\"", string cvv = $"\"{Cvv}\"", string amount = "1050") =>
        $$"""{"card_number":{{pan}},"expiry_month":4,"expiry_year":2099,"currency":"GBP","amount":{{amount}},"cvv":{{cvv}}}""";

    private static string Describe(FakeLogRecord log) =>
        string.Join('\n', [
            log.Message,
            log.Exception?.ToString(),
            .. (log.StructuredState ?? []).Select(pair => $"{pair.Key}={pair.Value}"),
            .. log.Scopes.Select(DescribeScope)
        ]);

    private static string DescribeScope(object? scope) =>
        scope is IEnumerable<KeyValuePair<string, object?>> pairs
            ? string.Join('\n', pairs.Select(pair => $"{pair.Key}={pair.Value}"))
            : $"{scope}";

    private static string Describe(Activity span) =>
        string.Join('\n', [
            span.DisplayName,
            span.StatusDescription,
            .. span.TagObjects.Select(tag => $"{tag.Key}={tag.Value}"),
            .. span.Events.SelectMany(item => item.Tags).Select(tag => $"{tag.Key}={tag.Value}")
        ]);

    private static void AssertNoCardData(string text)
    {
        Assert.DoesNotContain(Pan, text);
        Assert.DoesNotMatch(CvvPattern(), text);
    }

    // Whole numbers only, because a random id could contain the same four digits.
    [GeneratedRegex($@"(?<![\w.-]){Cvv}(?![\w.-])")]
    private static partial Regex CvvPattern();
}