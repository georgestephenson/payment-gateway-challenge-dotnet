using System.Net;
using System.Text.Json;

using PaymentGateway.Api.Payments.Domain;

using Polly;
using Polly.Timeout;

namespace PaymentGateway.Api.AcquiringBank;

public sealed class BankSimulatorClient(HttpClient httpClient) : IAcquiringBank
{
    public async Task<BankAuthorizationResult> AuthorizeAsync(PaymentDetails payment)
    {
        try
        {
            using var response = await httpClient.PostAsJsonAsync(
                "payments", new BankPaymentRequest(payment), BankJson.Options);

            if (response.IsSuccessStatusCode)
            {
                return await ReadDecisionAsync(response.Content);
            }

            return response.StatusCode switch
            {
                HttpStatusCode.ServiceUnavailable => new(BankOutcome.Unavailable),

                // A redirect or any other server error could have happened after the card was charged.
                < HttpStatusCode.BadRequest or >= HttpStatusCode.InternalServerError => new(BankOutcome.Unknown),
                _ => new(BankOutcome.Rejected)
            };
        }
        catch (HttpRequestException exception) when (FailedToConnect(exception))
        {
            return new(BankOutcome.Unavailable);
        }
        catch (OperationCanceledException exception) when (TimedOutConnecting(exception))
        {
            return new(BankOutcome.Unavailable);
        }
        catch (HttpRequestException)
        {
            return new(BankOutcome.Unknown);
        }
        catch (Exception exception) when (exception is TimeoutRejectedException or TaskCanceledException)
        {
            return new(BankOutcome.Unknown);
        }
        catch (ExecutionRejectedException)
        {
            // The circuit breaker is open or too many calls are in progress, so nothing was sent.
            return new(BankOutcome.Unavailable);
        }
    }

    private static async Task<BankAuthorizationResult> ReadDecisionAsync(HttpContent content)
    {
        try
        {
            var body = await content.ReadFromJsonAsync<BankPaymentResponse>(BankJson.Options);

            return body?.Authorized switch
            {
                true => new(BankOutcome.Authorized, body.AuthorizationCode),
                false => new(BankOutcome.Declined),
                null => new(BankOutcome.Unknown)
            };
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            // InvalidOperationException means the response names a charset that doesn't exist.
            return new(BankOutcome.Unknown);
        }
    }

    private static bool FailedToConnect(HttpRequestException exception) =>
        exception.HttpRequestError
            is HttpRequestError.ConnectionError
            or HttpRequestError.NameResolutionError
            or HttpRequestError.SecureConnectionError;

    // HttpClient.Timeout also wraps a TimeoutException, but that one has an inner exception of its own.
    internal static bool TimedOutConnecting(Exception? exception) =>
        exception is OperationCanceledException { InnerException: TimeoutException { InnerException: null } };
}