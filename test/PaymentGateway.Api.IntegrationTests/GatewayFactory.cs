using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

using PaymentGateway.Api.AcquiringBank;

namespace PaymentGateway.Api.IntegrationTests;

/// <summary>The real app with the bank replaced. Runs as Production, which is the stricter environment.</summary>
public sealed class GatewayFactory : WebApplicationFactory<Program>
{
    public GatewayFactory()
    {
        ClientOptions.BaseAddress = new Uri("https://gateway.example");
        ClientOptions.AllowAutoRedirect = false;
    }

    internal FakeBank Bank { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder
            .UseEnvironment("Production")
            .ConfigureTestServices(services => services.AddSingleton<IAcquiringBank>(Bank));
}