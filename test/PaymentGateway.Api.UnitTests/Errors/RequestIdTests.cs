using System.Diagnostics;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using PaymentGateway.Api.Errors;

namespace PaymentGateway.Api.UnitTests.Errors;

public class RequestIdTests
{
    [Fact]
    public void RequestIdFallsBackToTheConnectionWithoutATrace()
    {
        using var services = new ServiceCollection().AddErrorHandling().BuildServiceProvider();
        var options = services.GetRequiredService<IOptions<ProblemDetailsOptions>>().Value;
        var problem = new ProblemDetails();
        Activity.Current = null;

        options.CustomizeProblemDetails!(new ProblemDetailsContext
        {
            HttpContext = new DefaultHttpContext { TraceIdentifier = "connection-1" },
            ProblemDetails = problem
        });

        Assert.Equal("connection-1", problem.Extensions["request_id"]);
    }
}