using System.Diagnostics;

using Microsoft.Net.Http.Headers;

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

    /// <summary>
    /// Ignores the Accept header, because this API only answers in JSON. If the header rules JSON out, ASP.NET Core
    /// leaves request_id out of errors, or sends them as plain text.
    /// </summary>
    public static void UseJsonErrorsForEveryClient(this IApplicationBuilder app) =>
        app.Use((context, next) =>
        {
            context.Request.Headers.Remove(HeaderNames.Accept);
            return next(context);
        });

    /// <summary>
    /// Sends HSTS with errors too. UseHsts on its own isn't enough, because the exception handler clears the headers.
    /// </summary>
    public static void UseHstsOnEveryResponse(this IApplicationBuilder app)
    {
        var branch = app.New();
        branch.UseHsts();
        branch.Run(_ => Task.CompletedTask);
        var addHsts = branch.Build();

        app.Use((context, next) =>
        {
            context.Response.OnStarting(() => addHsts(context));
            return next(context);
        });
    }

    private static void AddRequestId(ProblemDetailsContext context)
    {
        var extensions = context.ProblemDetails.Extensions;

        // The framework's own id wraps the same trace id in a longer format. One id is easier to quote to support.
        extensions.Remove("trace_id");
        extensions["request_id"] = Activity.Current?.TraceId.ToString() ?? context.HttpContext.TraceIdentifier;
    }
}