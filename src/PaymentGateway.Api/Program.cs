using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.AspNetCore.Diagnostics.HealthChecks;

using Microsoft.OpenApi;

using PaymentGateway.Api.AcquiringBank;
using PaymentGateway.Api.Errors;
using PaymentGateway.Api.Observability;
using PaymentGateway.Api.Payments;

using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

// A payment is a few hundred bytes. The default limit is about 30 MB.
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 16 * 1024);

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;

    // The defaults accept "100" as a number, and silently keep the last of two duplicate fields.
    options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
    options.SerializerOptions.AllowDuplicateProperties = false;
});

// Version 3.0, because the ZAP security scan reads types wrongly from .NET's default, 3.1.
builder.Services.AddOpenApi(options => options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_0);
builder.Services.AddHealthChecks();
builder.Services.AddObservability(builder.Configuration);
builder.Services.AddErrorHandling();
builder.Services.AddAcquiringBank();
builder.Services.AddPayments();

var app = builder.Build();

// Stops a browser from treating a response as anything other than its declared type. Added as the response starts,
// because the exception handler clears headers that were set earlier.
app.Use((context, next) =>
{
    context.Response.OnStarting(() =>
    {
        context.Response.Headers.XContentTypeOptions = "nosniff";
        return Task.CompletedTask;
    });
    return next(context);
});

if (!app.Environment.IsDevelopment())
{
    app.UseHstsOnEveryResponse();
}

app.UseJsonErrorsForEveryClient();
app.UseExceptionHandler();

// Gives empty error responses, such as a 404 for an unknown URL, the same JSON format as every other error.
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}
else
{
    app.UseHttpsRedirection();
}

app.MapPayments();

// Liveness runs no checks: it only proves the process can answer requests.
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });

// Readiness doesn't check the bank, because a bank outage shouldn't take every instance out of rotation.
app.MapHealthChecks("/health/ready");

app.Run();