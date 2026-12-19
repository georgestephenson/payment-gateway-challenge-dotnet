using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace PaymentGateway.Api.IntegrationTests.Payments;

internal static class PaymentJson
{
    public const string Pan = "2222405343248877";
    public const string Cvv = "987";

    public static JsonObject Valid() => new()
    {
        ["card_number"] = Pan,
        ["expiry_month"] = 4,
        ["expiry_year"] = 2099,
        ["currency"] = "GBP",
        ["amount"] = 1050,
        ["cvv"] = Cvv
    };

    /// <summary>A valid payment with one field replaced by raw JSON, which may be invalid.</summary>
    public static string With(string field, string rawValue)
    {
        var json = Valid();
        json[field] = "REPLACE";
        return json.ToJsonString().Replace("\"REPLACE\"", rawValue, StringComparison.Ordinal);
    }

    public static Task<HttpResponseMessage> PostPaymentAsync(
        this HttpClient client,
        string json,
        string? idempotencyKey = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/payments") { Content = Content(json) };

        if (idempotencyKey is not null)
        {
            request.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
        }

        return client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    public static StringContent Content(string json) =>
        new(json, Encoding.UTF8, new MediaTypeHeaderValue("application/json"));

    public static async Task<JsonObject> ReadJsonAsync(this HttpResponseMessage response) =>
        JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!.AsObject();
}