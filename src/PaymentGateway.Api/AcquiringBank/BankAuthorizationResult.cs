namespace PaymentGateway.Api.AcquiringBank;

public sealed record BankAuthorizationResult(BankOutcome Outcome, string? AuthorizationCode = null);