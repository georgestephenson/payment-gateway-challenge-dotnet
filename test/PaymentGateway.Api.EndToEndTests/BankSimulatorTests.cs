using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.AspNetCore.Mvc.Testing;

namespace PaymentGateway.Api.EndToEndTests;

/// <summary>Runs the whole gateway against the real simulator. Start it with 'docker compose up -d bank_simulator'.</summary>
public sealed class BankSimulatorTests : IDisposable
{
    private readonly WebApplicationFactory<Program> _factory = new();
    private readonly HttpClient _client;

    public BankSimulatorTests()
    {
        _client = _factory.CreateClient(
            new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://gateway.example") });
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Theory]
    [InlineData("2222405343248877", "Authorized", "8877")]
    [InlineData("2222405343248878", "Declined", "8878")]
    public async Task PaymentIsProcessedAndCanBeRetrieved(string cardNumber, string status, string lastFour)
    {
        using var response = await PostAsync(cardNumber);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var payment = await ReadAsync(response);
        Assert.Equal(status, payment.GetProperty("status").GetString());
        Assert.Equal(lastFour, payment.GetProperty("card_number_last_four").GetString());

        using var retrieved = await _client.GetAsync(response.Headers.Location, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, retrieved.StatusCode);
        Assert.True(JsonElement.DeepEquals(payment, await ReadAsync(retrieved)));
    }

    [Fact]
    public async Task UnavailableBankIsReported()
    {
        using var response = await PostAsync("2222405343248870");

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Equal("bank_unavailable", (await ReadAsync(response)).GetProperty("error_codes")[0].GetString());
    }

    private Task<HttpResponseMessage> PostAsync(string cardNumber) =>
        _client.PostAsJsonAsync(
            "/api/payments",
            new { card_number = cardNumber, expiry_month = 4, expiry_year = 2099, currency = "GBP", amount = 100, cvv = "123" },
            TestContext.Current.CancellationToken);

    private static Task<JsonElement> ReadAsync(HttpResponseMessage response) =>
        response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
}