using System.Net;

namespace PaymentGateway.Api.UnitTests.AcquiringBank;

/// <summary>Stands in for the network: records each request and answers with whatever the test supplies.</summary>
internal sealed class StubBankHandler(Func<HttpResponseMessage> respond) : HttpMessageHandler
{
    public List<(HttpMethod Method, Uri? Uri, string Body)> Requests { get; } = [];

    public static StubBankHandler Returning(HttpStatusCode statusCode, string body = "") =>
        new(() => new HttpResponseMessage(statusCode) { Content = new StringContent(body) });

    public static StubBankHandler Throwing(Exception exception) => new(() => throw exception);

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var body = await request.Content!.ReadAsStringAsync(cancellationToken);
        Requests.Add((request.Method, request.RequestUri, body));
        return respond();
    }
}