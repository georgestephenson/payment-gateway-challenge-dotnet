using PaymentGateway.Api.Idempotency;

namespace PaymentGateway.Api.UnitTests.Idempotency;

public class IdempotencyKeyTests
{
    [Theory]
    [InlineData("a", true)]
    [InlineData("3f2504e0-4f89-41d3-9a0c-0305e82c3301", true)]
    [InlineData(" ~", true)]
    [InlineData("", false)]
    [InlineData("k,k", false)]
    [InlineData("cl\u00e9", false)]
    [InlineData("tab\t", false)]
    [InlineData("delete\u007f", false)]
    public void OnlyPrintableAsciiWithoutCommasIsValid(string key, bool expected) =>
        Assert.Equal(expected, IdempotencyKey.IsValid(key));

    [Theory]
    [InlineData(255, true)]
    [InlineData(256, false)]
    public void LengthIsLimited(int length, bool expected) =>
        Assert.Equal(expected, IdempotencyKey.IsValid(new string('k', length)));
}