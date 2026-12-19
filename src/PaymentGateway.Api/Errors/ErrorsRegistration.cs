using System.Diagnostics;

namespace PaymentGateway.Api.Errors;

public static class ErrorsRegistration
{
    public static IServiceCollection AddErrorHandling(this IServiceCollection services)
    {
        // Without this, a body that can't be read only reaches our handler in Development.
        services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
        services.AddExceptionHandler<BadRequestExceptionHandler>();
        services.AddProblemDetails(options => options.CustomizeProblemDetails = AddRequestId);
        return services;
    }

    private static void AddRequestId(ProblemDetailsContext context)
    {
        var extensions = context.ProblemDetails.Extensions;

        // The framework's own id wraps the same trace id in a longer format. One id is easier to quote to support.
        extensions.Remove("trace_id");
        extensions["request_id"] = Activity.Current?.TraceId.ToString() ?? context.HttpContext.TraceIdentifier;
    }
}