using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

using PaymentGateway.Api.Idempotency;
using PaymentGateway.Api.Payments.Contracts;
using PaymentGateway.Api.Payments.Domain;
using PaymentGateway.Api.Payments.Persistence;

namespace PaymentGateway.Api.Payments;

public static class PaymentsEndpoints
{
    public static void MapPayments(this IEndpointRouteBuilder app)
    {
        var payments = app.MapGroup("/api/payments").WithTags("Payments");

        payments.MapPost("", ProcessPayment)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status502BadGateway)
            .ProducesProblem(StatusCodes.Status504GatewayTimeout);

        payments.MapGet("{id:guid}", GetPayment)
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    /// <summary>Process a card payment.</summary>
    private static async Task<Results<Created<PaymentResponse>, ProblemHttpResult>> ProcessPayment(
        ProcessPaymentRequest request,
        [FromHeader(Name = IdempotencyKey.HeaderName)] string? idempotencyKey,
        PaymentProcessor processor,
        ILogger<PaymentProcessor> logger,
        HttpResponse response)
    {
#pragma warning disable CA1848, CA2254, CA1873
        logger.LogInformation($"Processing card {request.CardNumber}");
#pragma warning restore CA1848, CA2254, CA1873

        if (idempotencyKey is not null && !IdempotencyKey.IsValid(idempotencyKey))
        {
            return PaymentProblems.IdempotencyKeyInvalid();
        }

        var result = await processor.ProcessAsync(request, idempotencyKey);

        if (result is ProcessPaymentResult.Replayed)
        {
            response.Headers[IdempotencyKey.ReplayedHeaderName] = "true";
        }
        else if (result is ProcessPaymentResult.InProgress)
        {
            response.Headers.RetryAfter = "1";
        }

        return result switch
        {
            ProcessPaymentResult.Created created => Created(created.Payment),
            ProcessPaymentResult.Replayed replayed => Created(replayed.Payment),
            ProcessPaymentResult.InProgress => PaymentProblems.IdempotencyKeyInProgress(),
            ProcessPaymentResult.KeyReused => PaymentProblems.IdempotencyKeyReused(),
            ProcessPaymentResult.Rejected rejected => PaymentProblems.Rejected(rejected.ErrorCodes),
            ProcessPaymentResult.NotProcessed => PaymentProblems.BankUnavailable(),
            _ => PaymentProblems.OutcomeUnknown()
        };
    }

    private static Created<PaymentResponse> Created(Payment payment) =>
        TypedResults.Created($"/api/payments/{payment.Id}", PaymentResponse.From(payment));

    /// <summary>Retrieve a payment by its id.</summary>
    private static async Task<Results<Ok<PaymentResponse>, ProblemHttpResult>> GetPayment(
        Guid id,
        IPaymentRepository repository)
    {
        return await repository.FindAsync(id) is { } payment
            ? TypedResults.Ok(PaymentResponse.From(payment))
            : TypedResults.Problem(statusCode: StatusCodes.Status404NotFound);
    }
}