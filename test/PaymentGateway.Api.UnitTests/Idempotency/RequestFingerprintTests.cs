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
        Request with { Amount = 1051 }
    ];

    [Fact]
    public void SameRequestHasTheSameFingerprint() =>
        Assert.Equal(RequestFingerprint.Compute(Request), RequestFingerprint.Compute(Request with { }));

    [Theory]
    [MemberData(nameof(ChangedRequests), DisableDiscoveryEnumeration = true)]
    public void EveryFieldExceptTheCvvChangesTheFingerprint(ProcessPaymentRequest changed) =>
        Assert.NotEqual(RequestFingerprint.Compute(Request), RequestFingerprint.Compute(changed));

    [Theory]
    [InlineData("123")]
    [InlineData(null)]
    public void CvvIsNotPartOfTheFingerprint(string? cvv) =>
        Assert.Equal(RequestFingerprint.Compute(Request), RequestFingerprint.Compute(Request with { Cvv = cvv }));

    [Fact]
    public void FingerprintIsAHash()
    {
        var fingerprint = RequestFingerprint.Compute(Request);

        Assert.Equal(64, fingerprint.Length);
        Assert.DoesNotContain(TestPayments.Pan, fingerprint);
    }
}