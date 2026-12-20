using System.Net;
using System.Net.Sockets;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using PaymentGateway.Api.AcquiringBank;
using PaymentGateway.Api.Payments.Domain;

namespace PaymentGateway.Api.IntegrationTests.AcquiringBank;

/// <summary>Runs the configured client, with its timeouts and circuit breaker, against a real HTTP server.</summary>
public class BankConnectionTests
{
    [Fact]
    public async Task AuthorizedPaymentReturnsTheBanksCode()
    {
        await using var server = await BankServer.StartAsync(
            context => context.Response.WriteAsync("""{"authorized":true,"authorization_code":"abc"}"""));

        Assert.Equal(new BankAuthorizationResult(BankOutcome.Authorized, "abc"), await AuthorizeAsync(server.BaseUrl));
    }

    [Theory]
    [InlineData("/v1")]
    [InlineData("/v1/")]
    public async Task PathInTheBaseUrlIsKept(string path)
    {
        var requestPath = "";
        await using var server = await BankServer.StartAsync(context =>
        {
            requestPath = context.Request.Path;
            return context.Response.WriteAsync("""{"authorized":true}""");
        });

        await AuthorizeAsync(server.BaseUrl + path);

        Assert.Equal("/v1/payments", requestPath);
    }

    [Fact]
    public async Task FailedRequestIsNeverRetried()
    {
        await using var server = await BankServer.StartAsync(RespondUnavailable);

        Assert.Equal(BankOutcome.Unavailable, (await AuthorizeAsync(server.BaseUrl)).Outcome);
        Assert.Equal(1, server.RequestCount);
    }

    [Fact]
    public async Task RefusedConnectionIsUnavailable()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        Assert.Equal(BankOutcome.Unavailable, (await AuthorizeAsync($"http://127.0.0.1:{port}")).Outcome);
    }

    [Fact]
    public async Task ConnectionThatTimesOutIsUnavailable()
    {
        // The TLS handshake is never answered, so the client can't finish connecting.
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var result = await AuthorizeAsync($"https://127.0.0.1:{port}", "00:00:01");

        Assert.Equal(BankOutcome.Unavailable, result.Outcome);
    }

    [Fact]
    public async Task DroppedConnectionIsUnknown()
    {
        await using var server = await BankServer.StartAsync(context =>
        {
            context.Abort();
            return Task.CompletedTask;
        });

        Assert.Equal(BankOutcome.Unknown, (await AuthorizeAsync(server.BaseUrl)).Outcome);
        Assert.Equal(1, server.RequestCount);
    }

    [Fact]
    public async Task SlowResponseTimesOutAsUnknown()
    {
        await using var server = await BankServer.StartAsync(WaitForeverAsync);

        Assert.Equal(BankOutcome.Unknown, (await AuthorizeAsync(server.BaseUrl, "00:00:00.200")).Outcome);
        Assert.Equal(1, server.RequestCount);
    }

    [Fact]
    public async Task ResponseThatStallsAfterItsHeadersTimesOutAsUnknown()
    {
        await using var server = await BankServer.StartAsync(async context =>
        {
            await context.Response.WriteAsync("{", context.RequestAborted);
            await context.Response.Body.FlushAsync(context.RequestAborted);
            await WaitForeverAsync(context);
        });

        var result = await AuthorizeAsync(server.BaseUrl, "00:00:00.200")
            .WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Equal(BankOutcome.Unknown, result.Outcome);
    }

    [Fact]
    public async Task RedirectIsUnknownAndNotFollowed()
    {
        await using var server = await BankServer.StartAsync(context =>
        {
            context.Response.Redirect("/elsewhere", permanent: false, preserveMethod: true);
            return Task.CompletedTask;
        });

        Assert.Equal(BankOutcome.Unknown, (await AuthorizeAsync(server.BaseUrl)).Outcome);
        Assert.Equal(1, server.RequestCount);
    }

    [Fact]
    public async Task RepeatedFailuresOpenTheCircuit()
    {
        await using var server = await BankServer.StartAsync(RespondUnavailable);
        await using var factory = CreateFactory(server.BaseUrl);
        var bank = factory.Services.GetRequiredService<IAcquiringBank>();

        for (var i = 0; i < 150; i++)
        {
            Assert.Equal(BankOutcome.Unavailable, (await bank.AuthorizeAsync(CreateDetails())).Outcome);
        }

        Assert.Equal(100, server.RequestCount);
    }

    [Fact]
    public async Task RepeatedConnectTimeoutsOpenTheCircuit()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        await using var factory = CreateFactory($"https://127.0.0.1:{port}", "00:00:01");
        var bank = factory.Services.GetRequiredService<IAcquiringBank>();

        await Task.WhenAll(Enumerable.Range(0, 100).Select(_ => bank.AuthorizeAsync(CreateDetails())));
        while (listener.Pending())
        {
            (await listener.AcceptTcpClientAsync(TestContext.Current.CancellationToken)).Dispose();
        }

        Assert.Equal(BankOutcome.Unavailable, (await bank.AuthorizeAsync(CreateDetails())).Outcome);
        Assert.False(listener.Pending(), "The open circuit should have stopped the last call from connecting.");
    }

    [Theory]
    [InlineData("", "00:00:05", "BaseUrl")]
    [InlineData("not-a-url", "00:00:05", "BaseUrl")]
    [InlineData("http://", "00:00:05", "BaseUrl")]
    [InlineData("http://a b", "00:00:05", "BaseUrl")]
    [InlineData("ftp://bank.example", "00:00:05", "BaseUrl")]
    [InlineData("https://bank.example/v1?key=value", "00:00:05", "BaseUrl")]
    [InlineData("https://bank.example/v1#fragment", "00:00:05", "BaseUrl")]
    [InlineData("http://localhost:8080", "00:00:00", "Timeout")]
    [InlineData("http://localhost:8080", "00:10:00", "Timeout")]
    public async Task InvalidSettingsStopTheAppFromStarting(string baseUrl, string timeout, string setting)
    {
        // WebApplicationFactory starts the app on another thread, so it can report a disposed host instead of this error.
        var builder = Host.CreateApplicationBuilder(
            [$"--BankSimulator:BaseUrl={baseUrl}", $"--BankSimulator:Timeout={timeout}"]);
        builder.Services.AddAcquiringBank();
        using var host = builder.Build();

        var exception = await Assert.ThrowsAnyAsync<Exception>(
            () => host.StartAsync(TestContext.Current.CancellationToken));
        Assert.Contains($"'BankSimulatorOptions' members: '{setting}'", exception.Message);
    }

    private static Task RespondUnavailable(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        return Task.CompletedTask;
    }

    private static Task WaitForeverAsync(HttpContext context) =>
        Task.Delay(Timeout.InfiniteTimeSpan, context.RequestAborted);

    private static async Task<BankAuthorizationResult> AuthorizeAsync(string baseUrl, string timeout = "00:00:05")
    {
        await using var factory = CreateFactory(baseUrl, timeout);
        return await factory.Services.GetRequiredService<IAcquiringBank>().AuthorizeAsync(CreateDetails());
    }

    private static WebApplicationFactory<Program> CreateFactory(string baseUrl, string timeout = "00:00:05") =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder
            .UseSetting("BankSimulator:BaseUrl", baseUrl)
            .UseSetting("BankSimulator:Timeout", timeout));

    private static PaymentDetails CreateDetails()
    {
        Assert.True(CardNumber.TryCreate("2222405343248877", out var cardNumber));
        return new PaymentDetails(cardNumber, new ExpiryDate(4, 2027), "GBP", 1050, "123");
    }
}