using System.Net;
using System.Text.Json.Nodes;

using PaymentGateway.Api.AcquiringBank;

namespace PaymentGateway.Api.IntegrationTests.Payments;

public sealed class IdempotencyTests : IDisposable
{
    private const string Key = "order-1234";

    private readonly GatewayFactory _factory = new();
    private readonly HttpClient _client;

    public IdempotencyTests()
    {
        _client = _factory.CreateClient();
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Fact]
    public async Task ReplayReturnsTheSameResponse()
    {
        using var first = await _client.PostPaymentAsync(PaymentJson.Valid().ToJsonString(), Key);
        using var second = await _client.PostPaymentAsync(PaymentJson.Valid().ToJsonString(), Key);

        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        Assert.Equal(first.Headers.Location, second.Headers.Location);
        Assert.Equal((await first.ReadJsonAsync()).ToJsonString(), (await second.ReadJsonAsync()).ToJsonString());
        Assert.False(first.Headers.Contains("Idempotent-Replayed"));
        Assert.Equal(["true"], second.Headers.GetValues("Idempotent-Replayed"));
        Assert.Single(_factory.Bank.Received);
    }

    [Fact]
    public async Task FormattingAndPropertyOrderDoNotMatter()
    {
        var reordered = new JsonObject(PaymentJson.Valid().Reverse().Select(
            field => KeyValuePair.Create(field.Key, field.Value?.DeepClone())));

        using var first = await _client.PostPaymentAsync(PaymentJson.Valid().ToJsonString(), Key);
        using var second = await _client.PostPaymentAsync($"  {reordered}\n", Key);

        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        Assert.True(second.Headers.Contains("Idempotent-Replayed"));
        Assert.Single(_factory.Bank.Received);
    }

    [Fact]
    public async Task ReusingAKeyForADifferentPaymentIsRefused()
    {
        using var first = await _client.PostPaymentAsync(PaymentJson.Valid().ToJsonString(), Key);
        using var second = await _client.PostPaymentAsync(PaymentJson.With("amount", "1"), Key);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, second.StatusCode);
        var problem = await second.ReadJsonAsync();
        Assert.Equal("idempotency_key_reused", problem["error_codes"]![0]!.GetValue<string>());
        Assert.False(problem.ContainsKey("payment_status"));
        Assert.Single(_factory.Bank.Received);
    }

    [Fact]
    public async Task ParallelRequestsWithOneKeyOnlyChargeOnce()
    {
        var bankAnswer = new TaskCompletionSource<BankAuthorizationResult>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        _factory.Bank.Respond = () => bankAnswer.Task;

        var requests = Enumerable.Range(0, 100)
            .Select(_ => _client.PostPaymentAsync(PaymentJson.Valid().ToJsonString(), Key))
            .ToList();

        // The bank doesn't answer until every other request has been turned away.
        for (var i = 0; i < 99; i++)
        {
            var finished = await Task.WhenAny(requests)
                .WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            requests.Remove(finished);

            using var conflict = await finished;
            Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
            Assert.Equal(TimeSpan.FromSeconds(1), conflict.Headers.RetryAfter?.Delta);
            Assert.Equal(
                "idempotency_key_in_progress",
                (await conflict.ReadJsonAsync())["error_codes"]![0]!.GetValue<string>());
        }

        bankAnswer.SetResult(new BankAuthorizationResult(BankOutcome.Authorized, "bank-code"));

        using var created = await Assert.Single(requests);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Single(_factory.Bank.Received);
    }

    [Fact]
    public async Task FailedPaymentCanBeRetriedWithTheSameKey()
    {
        _factory.Bank.Returns(BankOutcome.Unavailable);
        using var failed = await _client.PostPaymentAsync(PaymentJson.Valid().ToJsonString(), Key);
        Assert.Equal(HttpStatusCode.BadGateway, failed.StatusCode);

        _factory.Bank.Returns(BankOutcome.Authorized);
        using var retried = await _client.PostPaymentAsync(PaymentJson.Valid().ToJsonString(), Key);

        Assert.Equal(HttpStatusCode.Created, retried.StatusCode);
        Assert.False(retried.Headers.Contains("Idempotent-Replayed"));
    }

    [Theory]
    [InlineData(Key, Key)]
    [InlineData($"{Key}, {Key}")]
    public async Task RepeatedKeyHeaderIsABadRequest(params string[] values)
    {
        using var first = await _client.PostPaymentAsync(PaymentJson.Valid().ToJsonString(), Key);

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/payments")
        {
            Content = PaymentJson.Content(PaymentJson.Valid().ToJsonString())
        };
        request.Headers.TryAddWithoutValidation("Idempotency-Key", values);
        using var retry = await _client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, retry.StatusCode);
        Assert.Equal(
            "idempotency_key_invalid", (await retry.ReadJsonAsync())["error_codes"]![0]!.GetValue<string>());
        Assert.Single(_factory.Bank.Received);
    }

    [Fact]
    public async Task InvalidKeyIsABadRequest()
    {
        using var response = await _client.PostPaymentAsync(PaymentJson.Valid().ToJsonString(), new string('k', 256));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(
            "idempotency_key_invalid", (await response.ReadJsonAsync())["error_codes"]![0]!.GetValue<string>());
        Assert.Empty(_factory.Bank.Received);
    }
}