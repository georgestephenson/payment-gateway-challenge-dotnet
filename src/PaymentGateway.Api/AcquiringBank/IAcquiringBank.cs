using PaymentGateway.Api.Payments.Domain;

namespace PaymentGateway.Api.AcquiringBank;

public interface IAcquiringBank
{
    /// <summary>Asks the bank to authorise a payment. Failures are returned as outcomes, not thrown.</summary>
    /// <remarks>
    /// There is deliberately no cancellation token. If a merchant disconnects, we still need the bank's answer,
    /// or a customer could be charged with no record of it. Timeouts limit the wait instead.
    /// </remarks>
    Task<BankAuthorizationResult> AuthorizeAsync(PaymentDetails payment);
}