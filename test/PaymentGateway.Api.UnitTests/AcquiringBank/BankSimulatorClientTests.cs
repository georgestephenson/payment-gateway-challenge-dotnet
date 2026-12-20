using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

using PaymentGateway.Api.AcquiringBank;

using Polly.CircuitBreaker;
using Polly.RateLimiting;
using Polly.Timeout;

namespace PaymentGateway.Api.UnitTests.AcquiringBank;

public class BankSimulatorClientTests
{
    [Fact]
    public async Task RequestMatchesTheBanksFormat()
    {
        var handler = StubBankHandler.Returning(HttpStatusCode.OK, """{"authorized":true,"authorization_code":"abc"}""");

        await AuthorizeAsync(handler);

        var (method, uri, body) = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, method);
        Assert.Equal(new Uri("http://bank.example/payments"), uri);

        var expected = """
            {"card_number":"2222405343248877","expiry_date":"04/2027","currency":"GBP","amount":1050,"cvv":"987"}
            """;
        Assert.True(JsonElement.DeepEquals(JsonElement.Parse(expected), JsonElement.Parse(body)), body);
    }

    [Theory]
    [InlineData("""{"authorized":true,"authorization_code":"abc"}""", BankOutcome.Authorized, "abc")]
    [InlineData("""{"authorized":true}""", BankOutcome.Authorized, null)]
    [InlineData("""{"authorized":false,"authorization_code":""}""", BankOutcome.Declined, null)]
    [InlineData("""{"authorized":false}""", BankOutcome.Declined, null)]
    public async Task BankDecisionIsMapped(string body, BankOutcome outcome, string? authorizationCode)
    {
        var result = await AuthorizeAsync(StubBankHandler.Returning(HttpStatusCode.OK, body));

        Assert.Equal(new BankAuthorizationResult(outcome, authorizationCode), result);
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("<html></html>")]
    [InlineData("""{"authorized":null}""")]
    [InlineData("""{"authorized":"yes"}""")]
    [InlineData("""{"authorized":tr""")]
    public async Task UnreadableSuccessMeansTheOutcomeIsUnknown(string body)
    {
        var result = await AuthorizeAsync(StubBankHandler.Returning(HttpStatusCode.OK, body));

        Assert.Equal(new BankAuthorizationResult(BankOutcome.Unknown), result);
    }

    [Fact]
    public async Task SuccessWithAnUnknownCharsetMeansTheOutcomeIsUnknown()
    {
        var content = new StringContent(
            """{"authorized":true}""", new MediaTypeHeaderValue("application/json", "utf8x"));
        var handler = new StubBankHandler(() => new HttpResponseMessage(HttpStatusCode.OK) { Content = content });

        Assert.Equal(new BankAuthorizationResult(BankOutcome.Unknown), await AuthorizeAsync(handler));
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, BankOutcome.Unavailable)]
    [InlineData(HttpStatusCode.InternalServerError, BankOutcome.Unknown)]
    [InlineData(HttpStatusCode.GatewayTimeout, BankOutcome.Unknown)]
    [InlineData((HttpStatusCode)599, BankOutcome.Unknown)]
    [InlineData(HttpStatusCode.NoContent, BankOutcome.Unknown)]
    [InlineData(HttpStatusCode.BadRequest, BankOutcome.Rejected)]
    [InlineData(HttpStatusCode.NotFound, BankOutcome.Rejected)]
    [InlineData((HttpStatusCode)499, BankOutcome.Rejected)]
    [InlineData(HttpStatusCode.MultipleChoices, BankOutcome.Unknown)]
    [InlineData(HttpStatusCode.SeeOther, BankOutcome.Unknown)]
    [InlineData(HttpStatusCode.TemporaryRedirect, BankOutcome.Unknown)]
    [InlineData((HttpStatusCode)399, BankOutcome.Unknown)]
    public async Task UnsuccessfulStatusIsMapped(HttpStatusCode statusCode, BankOutcome expected)
    {
        var result = await AuthorizeAsync(StubBankHandler.Returning(statusCode, "{}"));

        Assert.Equal(new BankAuthorizationResult(expected), result);
    }

    [Theory]
    [InlineData(HttpRequestError.ConnectionError, BankOutcome.Unavailable)]
    [InlineData(HttpRequestError.NameResolutionError, BankOutcome.Unavailable)]
    [InlineData(HttpRequestError.SecureConnectionError, BankOutcome.Unavailable)]
    [InlineData(HttpRequestError.ResponseEnded, BankOutcome.Unknown)]
    [InlineData(HttpRequestError.Unknown, BankOutcome.Unknown)]
    public async Task ConnectionFailureIsOnlyUnavailableIfNothingWasSent(HttpRequestError error, BankOutcome expected)
    {
        var result = await AuthorizeAsync(StubBankHandler.Throwing(new HttpRequestException(error)));

        Assert.Equal(new BankAuthorizationResult(expected), result);
    }

    public static TheoryData<Exception, BankOutcome> ResilienceFailures => new()
    {
        { new BrokenCircuitException(), BankOutcome.Unavailable },
        { new RateLimiterRejectedException(), BankOutcome.Unavailable },
        { new TimeoutRejectedException(), BankOutcome.Unknown },
        { new TaskCanceledException(), BankOutcome.Unknown },

        // SocketsHttpHandler.ConnectTimeout
        { new TaskCanceledException(null, new TimeoutException()), BankOutcome.Unavailable },

        // HttpClient.Timeout
        {
            new TaskCanceledException(null, new TimeoutException(null, new TaskCanceledException())),
            BankOutcome.Unknown
        }
    };

    [Theory]
    [MemberData(nameof(ResilienceFailures), DisableDiscoveryEnumeration = true)]
    public async Task ResilienceFailureIsMapped(Exception exception, BankOutcome expected)
    {
        var result = await AuthorizeAsync(StubBankHandler.Throwing(exception));

        Assert.Equal(new BankAuthorizationResult(expected), result);
    }

    [Fact]
    public async Task UnexpectedExceptionIsNotHidden() =>
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => AuthorizeAsync(StubBankHandler.Throwing(new InvalidOperationException())));

    private static async Task<BankAuthorizationResult> AuthorizeAsync(StubBankHandler handler)
    {
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://bank.example") };
        return await new BankSimulatorClient(httpClient).AuthorizeAsync(TestPayments.CreateDetails());
    }
}