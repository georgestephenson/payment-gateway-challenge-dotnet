using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;

using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

using PaymentGateway.Api.AcquiringBank;
using PaymentGateway.Api.Payments.Domain;
using PaymentGateway.Api.Payments.Persistence;

namespace PaymentGateway.Api.IntegrationTests.Payments;

public sealed class PaymentsApiTests : IDisposable
{
    private readonly GatewayFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    [Theory]
    [InlineData("Authorized")]
    [InlineData("Declined")]
    public async Task ProcessedPaymentIsReturnedAndCanBeRetrieved(string status)
    {
        _factory.Bank.Returns(Enum.Parse<BankOutcome>(status));
        using var client = _factory.CreateClient();

        using var response = await client.PostPaymentAsync(PaymentJson.Valid().ToJsonString());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.ReadJsonAsync();
        var id = body["id"]!.GetValue<Guid>();
        AssertJson(
            $$"""
            {
              "id": "{{id}}",
              "status": "{{status}}",
              "card_number_last_four": "8877",
              "expiry_month": 4,
              "expiry_year": 2099,
              "currency": "GBP",
              "amount": 1050
            }
            """,
            body);
        Assert.Equal($"/api/payments/{id}", response.Headers.Location?.OriginalString);

        using var retrieved = await GetAsync(client, response.Headers.Location!.OriginalString);
        Assert.Equal(HttpStatusCode.OK, retrieved.StatusCode);
        AssertJson(body.ToJsonString(), await retrieved.ReadJsonAsync());
    }

    [Fact]
    public async Task LastFourDigitsKeepTheirLeadingZeros()
    {
        using var client = _factory.CreateClient();

        using var response = await client.PostPaymentAsync(PaymentJson.With("card_number", "\"2222405343240012\""));

        Assert.Equal("0012", (await response.ReadJsonAsync())["card_number_last_four"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("0194a3c2-7f1e-7b6a-9d2c-3e4f5a6b7c8d")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("not-a-guid")]
    public async Task UnknownPaymentIsNotFound(string id)
    {
        using var client = _factory.CreateClient();

        using var response = await GetAsync(client, $"/api/payments/{id}");

        await AssertProblemAsync(response, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task InvalidPaymentIsRejectedWithEveryErrorCode()
    {
        using var client = _factory.CreateClient();

        using var response = await client.PostPaymentAsync("""{"card_number":"123","expiry_month":1,"expiry_year":2020}""");

        var problem = await AssertProblemAsync(response, HttpStatusCode.UnprocessableEntity);
        Assert.Equal("Payment rejected", problem["title"]!.GetValue<string>());
        Assert.Equal("request_invalid", problem["error_type"]!.GetValue<string>());
        Assert.Equal("Rejected", problem["payment_status"]!.GetValue<string>());
        AssertJson(
            """["card_number_invalid","card_expired","currency_required","amount_required","cvv_required"]""",
            problem["error_codes"]);
        Assert.Empty(_factory.Bank.Received);
    }

    [Theory]
    [InlineData("card_number", "2222405343248877", "card_number_invalid")]
    [InlineData("expiry_month", "\"4\"", "expiry_month_invalid")]
    [InlineData("expiry_year", "2027.5", "expiry_year_invalid")]
    [InlineData("currency", "826", "currency_not_supported")]
    [InlineData("amount", "10.5", "amount_invalid")]
    [InlineData("amount", "1e2", "amount_invalid")]
    [InlineData("amount", "\"100\"", "amount_invalid")]
    [InlineData("amount", "2147483648", "amount_invalid")]
    [InlineData("amount", "{}", "amount_invalid")]
    [InlineData("amount", "true", "amount_invalid")]
    [InlineData("amount", "null", "amount_required")]
    [InlineData("cvv", "123", "cvv_invalid")]
    [InlineData("cvv", "[1]", "cvv_invalid")]
    public async Task FieldOfTheWrongTypeIsRejected(string field, string rawValue, string expectedCode)
    {
        using var client = _factory.CreateClient();

        using var response = await client.PostPaymentAsync(PaymentJson.With(field, rawValue));

        var problem = await AssertProblemAsync(response, HttpStatusCode.UnprocessableEntity);
        Assert.Equal("Rejected", problem["payment_status"]!.GetValue<string>());
        AssertJson($"""["{expectedCode}"]""", problem["error_codes"]);
        Assert.Empty(_factory.Bank.Received);
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("\"text\"")]
    [InlineData("{\"amount\":1")]
    [InlineData("{\"amount\":tru}")]
    [InlineData("{\"amount\":1,\"amount\":2}")]
    [InlineData("{} {}")]
    [InlineData("""{"\ud800":1}""")]
    public async Task MalformedBodyIsABadRequest(string body)
    {
        using var client = _factory.CreateClient();

        using var response = await client.PostPaymentAsync(body);

        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.False(problem.ContainsKey("payment_status"));
        Assert.Empty(_factory.Bank.Received);
    }

    [Fact]
    public async Task UnknownPropertyIsIgnored()
    {
        var json = PaymentJson.Valid();
        json["reference"] = new JsonObject { ["order"] = 1 };
        using var client = _factory.CreateClient();

        using var response = await client.PostPaymentAsync(json.ToJsonString());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task BodyThatIsNotJsonIsUnsupported()
    {
        using var client = _factory.CreateClient();
        using var content = new StringContent(PaymentJson.Valid().ToJsonString());

        using var response = await client.PostAsync("/api/payments", content, TestContext.Current.CancellationToken);

        await AssertProblemAsync(response, HttpStatusCode.UnsupportedMediaType);
    }

    [Theory]
    [InlineData("utf-8", HttpStatusCode.Created)]
    [InlineData("bogus", HttpStatusCode.UnsupportedMediaType)]
    public async Task UnknownCharsetIsUnsupported(string charset, HttpStatusCode expected)
    {
        using var client = _factory.CreateClient();
        using var content = new StringContent(
            PaymentJson.Valid().ToJsonString(), new MediaTypeHeaderValue("application/json", charset));

        using var response = await client.PostAsync("/api/payments", content, TestContext.Current.CancellationToken);

        Assert.Equal(expected, response.StatusCode);
        if (expected != HttpStatusCode.Created)
        {
            await AssertProblemAsync(response, expected);
            Assert.Empty(_factory.Bank.Received);
        }
    }

    [Theory]
    [InlineData("text/html")]
    [InlineData("text/plain")]
    [InlineData("application/xml")]
    public async Task ErrorFormatDoesNotDependOnTheAcceptHeader(string accept)
    {
        _factory.Bank.Returns(BankOutcome.Unavailable);
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("Accept", accept);

        using var malformed = await client.PostPaymentAsync("{");
        using var rejected = await client.PostPaymentAsync("{}");
        using var bankUnavailable = await client.PostPaymentAsync(PaymentJson.Valid().ToJsonString());
        using var unknownUrl = await GetAsync(client, "/nope");

        await AssertProblemAsync(malformed, HttpStatusCode.BadRequest);
        await AssertProblemAsync(rejected, HttpStatusCode.UnprocessableEntity);
        await AssertProblemAsync(bankUnavailable, HttpStatusCode.BadGateway);
        await AssertProblemAsync(unknownUrl, HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("{", HttpStatusCode.BadRequest)]
    [InlineData("{}", HttpStatusCode.UnprocessableEntity)]
    [InlineData("""{"amount":"1"}""", HttpStatusCode.UnprocessableEntity)]
    public async Task SecurityHeadersAreSentWithErrors(string body, HttpStatusCode expected)
    {
        using var client = _factory.CreateClient();

        using var response = await client.PostPaymentAsync(body);

        Assert.Equal(expected, response.StatusCode);
        Assert.Single(response.Headers.GetValues("Strict-Transport-Security"));
        Assert.True(response.Headers.Contains("X-Content-Type-Options"));
    }

    [Theory]
    [InlineData(16 * 1024, HttpStatusCode.Created)]
    [InlineData((16 * 1024) + 1, HttpStatusCode.RequestEntityTooLarge)]
    public async Task BodyIsLimitedTo16Kilobytes(int size, HttpStatusCode expected)
    {
        // The in-memory test server doesn't enforce the limit, so this needs the real one.
        // Development, because the real server listens on plain HTTP here. Without the URL setting, it would use port
        // 5000, and fail wherever something else already does.
        using var factory = _factory.WithWebHostBuilder(builder => builder
            .UseSetting("environment", "Development")
            .UseSetting("urls", "http://127.0.0.1:0"));
        factory.UseKestrel();
        factory.StartServer();
        var addresses = factory.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!;
        using var client = new HttpClient { BaseAddress = new Uri(addresses.Addresses.Single()) };

        using var response = await client.PostPaymentAsync(PaymentJson.Valid().ToJsonString().PadRight(size));

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData("Unavailable", HttpStatusCode.BadGateway, "bank_unavailable")]
    [InlineData("Rejected", HttpStatusCode.BadGateway, "bank_unavailable")]
    [InlineData("Unknown", HttpStatusCode.GatewayTimeout, "payment_outcome_unknown")]
    public async Task BankFailureIsReported(string outcome, HttpStatusCode expected, string expectedCode)
    {
        _factory.Bank.Returns(Enum.Parse<BankOutcome>(outcome));
        using var client = _factory.CreateClient();

        using var response = await client.PostPaymentAsync(PaymentJson.Valid().ToJsonString());

        var problem = await AssertProblemAsync(response, expected);
        Assert.Equal("processing_error", problem["error_type"]!.GetValue<string>());
        AssertJson($"""["{expectedCode}"]""", problem["error_codes"]);
    }

    [Theory]
    [InlineData("Production", null)]
    [InlineData("Production", "utf-8")]
    [InlineData("Development", null)]
    public async Task UnexpectedErrorDoesNotLeakDetails(string environment, string? charset)
    {
        _factory.Bank.Respond = () => throw new InvalidOperationException("internal detail");
        using var factory = _factory.WithWebHostBuilder(builder => builder.UseSetting("environment", environment));
        using var client = factory.CreateClient();

        // Only an unknown charset is a 415. Without one, or with a known one, a real error must stay a 500.
        using var content = new StringContent(
            PaymentJson.Valid().ToJsonString(), new MediaTypeHeaderValue("application/json", charset));

        using var response = await client.PostAsync("/api/payments", content, TestContext.Current.CancellationToken);

        var problem = await AssertProblemAsync(response, HttpStatusCode.InternalServerError);
        Assert.DoesNotContain("internal detail", problem.ToJsonString());
        Assert.DoesNotContain("InvalidOperationException", problem.ToJsonString());
    }

    [Fact]
    public async Task RequestIdIsTheCallersTraceId()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("traceparent", "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01");

        using var response = await client.PostPaymentAsync("{}");

        var problem = await response.ReadJsonAsync();
        Assert.Equal("4bf92f3577b34da6a3ce929d0e0e4736", problem["request_id"]!.GetValue<string>());
        Assert.False(problem.ContainsKey("trace_id"));
    }

    [Fact]
    public async Task PaymentIsStoredEvenIfTheMerchantDisconnects()
    {
        var repository = new RecordingRepository();
        var bankCalled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var bankAnswer =
            new TaskCompletionSource<BankAuthorizationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _factory.Bank.Respond = () =>
        {
            bankCalled.SetResult();
            return bankAnswer.Task;
        };
        using var factory = _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(
            services => services.AddSingleton<IPaymentRepository>(repository)));
        using var client = factory.CreateClient();
        using var disconnect = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using var content = PaymentJson.Content(PaymentJson.Valid().ToJsonString());

        var request = client.PostAsync("/api/payments", content, disconnect.Token);
        await bankCalled.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await disconnect.CancelAsync();
        bankAnswer.SetResult(new BankAuthorizationResult(BankOutcome.Authorized, "bank-code"));

        var payment = await repository.Added.Task.WaitAsync(
            TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal(PaymentStatus.Authorized, payment.Status);

        // The test server only reports the disconnect once the app has finished with the request.
        await Record.ExceptionAsync(() => request);
    }

    [Fact]
    public async Task OpenApiDocumentListsEveryResponse()
    {
        using var factory = _factory.WithWebHostBuilder(builder => builder.UseSetting("environment", "Development"));
        using var client = factory.CreateClient();

        using var response = await GetAsync(client, "/openapi/v1.json");

        var paths = (await response.ReadJsonAsync())["paths"]!;
        Assert.Equal(
            ["201", "400", "409", "413", "415", "422", "502", "504"],
            paths["/api/payments"]!["post"]!["responses"]!.AsObject().Select(entry => entry.Key).Order());
        Assert.Equal(
            ["200", "404"],
            paths["/api/payments/{id}"]!["get"]!["responses"]!.AsObject().Select(entry => entry.Key).Order());
    }

    [Fact]
    public async Task OpenApiDocumentDescribesTheRulesAndErrors()
    {
        using var factory = _factory.WithWebHostBuilder(builder => builder.UseSetting("environment", "Development"));
        using var client = factory.CreateClient();

        using var response = await GetAsync(client, "/openapi/v1.json");

        var schemas = (await response.ReadJsonAsync())["components"]!["schemas"]!;
        var request = schemas["ProcessPaymentRequest"]!;
        AssertJson(
            """["card_number","expiry_month","expiry_year","currency","amount","cvv"]""", request["required"]);

        var fields = request["properties"]!.AsObject();
        Assert.All(fields, field => Assert.Null(field.Value!["nullable"]));
        AssertLimits(fields["card_number"], "minLength", 14, "maxLength", 19);
        AssertLimits(fields["expiry_month"], "minimum", 1, "maximum", 12);
        AssertLimits(fields["expiry_year"], "minimum", 1000, "maximum", 9999);
        AssertLimits(fields["amount"], "minimum", 1, "maximum", int.MaxValue);
        AssertLimits(fields["cvv"], "minLength", 3, "maxLength", 4);
        Assert.Equal("^(GBP|USD|EUR)$", fields["currency"]!["pattern"]!.GetValue<string>());

        AssertJson("""["Authorized","Declined"]""", schemas["PaymentStatus"]!["enum"]);
        Assert.Superset(
            new HashSet<string> { "request_id", "error_type", "error_codes", "payment_status" },
            schemas["ProblemDetails"]!["properties"]!.AsObject().Select(field => field.Key).ToHashSet());
    }

    private static void AssertLimits(JsonNode? field, string minName, int min, string maxName, int max)
    {
        Assert.Equal(min, field![minName]!.GetValue<int>());
        Assert.Equal(max, field[maxName]!.GetValue<int>());
    }

    private static Task<HttpResponseMessage> GetAsync(HttpClient client, string path) =>
        client.GetAsync(path, TestContext.Current.CancellationToken);

    private static void AssertJson(string expected, JsonNode? actual) =>
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), actual), actual?.ToJsonString());

    private static async Task<JsonObject> AssertProblemAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.Equal(expected, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.ReadJsonAsync();
        Assert.Equal((int)expected, problem["status"]!.GetValue<int>());
        Assert.NotEmpty(problem["request_id"]!.GetValue<string>());
        return problem;
    }

    private sealed class RecordingRepository : IPaymentRepository
    {
        // Otherwise the test would resume inside the request and wait for itself when it shuts the app down.
        public TaskCompletionSource<Payment> Added { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task AddAsync(Payment payment)
        {
            Added.SetResult(payment);
            return Task.CompletedTask;
        }

        public Task<Payment?> FindAsync(Guid id) => throw new NotSupportedException();
    }
}