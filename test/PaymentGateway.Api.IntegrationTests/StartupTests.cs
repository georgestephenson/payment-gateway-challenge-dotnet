using System.Net;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Hosting;

namespace PaymentGateway.Api.IntegrationTests;

public class StartupTests
{
    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task HealthEndpointsReportHealthy(string path)
    {
        using var factory = CreateFactory(Environments.Production);
        using var client = CreateHttpsClient(factory);

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("Development", HttpStatusCode.OK)]
    [InlineData("Production", HttpStatusCode.NotFound)]
    public async Task ApiDocumentationIsOnlyServedInDevelopment(string environment, HttpStatusCode expected)
    {
        using var factory = CreateFactory(environment);
        using var client = CreateHttpsClient(factory);

        using var document = await client.GetAsync("/openapi/v1.json", TestContext.Current.CancellationToken);
        using var ui = await client.GetAsync("/scalar/", TestContext.Current.CancellationToken);

        Assert.Equal(expected, document.StatusCode);
        Assert.Equal(expected, ui.StatusCode);
    }

    [Theory]
    [InlineData("Development", false)]
    [InlineData("Production", true)]
    public async Task HstsIsOnlySentOutsideDevelopment(string environment, bool expected)
    {
        using var factory = CreateFactory(environment);
        using var client = CreateHttpsClient(factory);

        using var response = await client.GetAsync("/health/live", TestContext.Current.CancellationToken);

        Assert.Equal(expected, response.Headers.Contains("Strict-Transport-Security"));
    }

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/unknown")]
    public async Task BrowsersAreToldNotToGuessTheContentType(string path)
    {
        using var factory = CreateFactory(Environments.Production);
        using var client = CreateHttpsClient(factory);

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        Assert.Equal(["nosniff"], response.Headers.GetValues("X-Content-Type-Options"));
    }

    [Fact]
    public async Task HttpIsRedirectedToHttpsInProduction()
    {
        using var factory = CreateFactory(Environments.Production);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("http://gateway.example")
        });

        using var response = await client.GetAsync("/health/live", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.TemporaryRedirect, response.StatusCode);
        Assert.Equal(new Uri("https://gateway.example/health/live"), response.Headers.Location);
    }

    // The proxy ends HTTPS and calls the gateway over HTTP. Without the setting, that would redirect forever.
    [Fact]
    public async Task HttpsProxyIsNotRedirectedWhenForwardedHeadersAreEnabled()
    {
        using var production = CreateFactory(Environments.Production);
        using var factory = production.WithWebHostBuilder(
            builder => builder.UseSetting("FORWARDEDHEADERS_ENABLED", "true"));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("http://gateway.example")
        });
        client.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");

        using var response = await client.GetAsync("/health/live", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.Contains("Strict-Transport-Security"));
    }

    private static WebApplicationFactory<Program> CreateFactory(string environment) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder.UseEnvironment(environment));

    // HSTS is never sent to localhost, so the tests use a realistic host name.
    private static HttpClient CreateHttpsClient(WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://gateway.example") });
}