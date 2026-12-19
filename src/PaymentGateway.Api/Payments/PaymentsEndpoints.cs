using Microsoft.AspNetCore.Http.HttpResults;

using PaymentGateway.Api.Payments.Contracts;
using PaymentGateway.Api.Payments.Persistence;

namespace PaymentGateway.Api.Payments;

public static class PaymentsEndpoints
{
    public static void MapPayments(this IEndpointRouteBuilder app)
    {
        var payments = app.MapGroup("/api/payments").WithTags("Payments");

        payments.MapPost("", ProcessPayment)
            .ProducesProblem(StatusCodes.Status400BadRequest)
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
        PaymentProcessor processor)
    {
        return await processor.ProcessAsync(request) switch
        {
            ProcessPaymentResult.Created created => TypedResults.Created(
                $"/api/payments/{created.Payment.Id}", PaymentResponse.From(created.Payment)),
            ProcessPaymentResult.Rejected rejected => PaymentProblems.Rejected(rejected.ErrorCodes),
            ProcessPaymentResult.NotProcessed => PaymentProblems.BankUnavailable(),
            _ => PaymentProblems.OutcomeUnknown()
        };
    }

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