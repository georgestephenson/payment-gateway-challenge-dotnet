namespace PaymentGateway.Api.AcquiringBank;

public enum BankOutcome
{
    Authorized,
    Declined,

    /// <summary>The bank didn't process the request, so nothing was charged.</summary>
    Unavailable,

    /// <summary>The request was sent but the answer never arrived or couldn't be read. The card may have been charged.</summary>
    Unknown,

    /// <summary>The bank refused our request as invalid. We validate first, so this is a bug on our side.</summary>
    Rejected
}