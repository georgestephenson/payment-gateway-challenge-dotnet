using Microsoft.AspNetCore.Diagnostics.HealthChecks;

using PaymentGateway.Api.AcquiringBank;

using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();
builder.Services.AddAcquiringBank();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}
else
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

// Liveness runs no checks: it only proves the process can answer requests.
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });

// Readiness doesn't check the bank, because a bank outage shouldn't take every instance out of rotation.
app.MapHealthChecks("/health/ready");

app.Run();