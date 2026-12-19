using PaymentGateway.Api.Idempotency;
using PaymentGateway.Api.Payments.Contracts;

namespace PaymentGateway.Api.UnitTests.Idempotency;

public class RequestFingerprintTests
{
    private static readonly ProcessPaymentRequest Request = new()
    {
        CardNumber = TestPayments.Pan,
        ExpiryMonth = 4,
        ExpiryYear = 2027,
        Currency = "GBP",
        Amount = 1050,
        Cvv = TestPayments.Cvv
    };

    public static TheoryData<ProcessPaymentRequest> ChangedRequests =>
    [
        Request with { CardNumber = "2222405343248879" },
        Request with { ExpiryMonth = 5 },
        Request with { ExpiryYear = 2028 },
        Request with { Currency = "USD" },
        Request with { Amount = 1051 },
        Request with { Cvv = "123" },
        Request with { Cvv = null }
    ];

    [Fact]
    public void SameRequestHasTheSameFingerprint() =>
        Assert.Equal(RequestFingerprint.Compute(Request), RequestFingerprint.Compute(Request with { }));

    [Theory]
    [MemberData(nameof(ChangedRequests), DisableDiscoveryEnumeration = true)]
    public void EveryFieldChangesTheFingerprint(ProcessPaymentRequest changed) =>
        Assert.NotEqual(RequestFingerprint.Compute(Request), RequestFingerprint.Compute(changed));

    [Fact]
    public void FingerprintIsAHash()
    {
        var fingerprint = RequestFingerprint.Compute(Request);

        Assert.Equal(64, fingerprint.Length);
        Assert.DoesNotContain(TestPayments.Pan, fingerprint);
    }
}