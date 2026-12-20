using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

using PaymentGateway.Api.Payments.Contracts;

namespace PaymentGateway.Api;

/// <summary>Sets up the OpenAPI document, and fills in what .NET can't work out from the types.</summary>
public static class ApiDocumentation
{
    public static IServiceCollection AddApiDocumentation(this IServiceCollection services) =>
        services.AddOpenApi(options =>
        {
            // Version 3.0, because the ZAP security scan reads types wrongly from .NET's default, 3.1.
            options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_0;
            options.AddSchemaTransformer((schema, context, _) =>
            {
                Complete(schema, context);
                return Task.CompletedTask;
            });
        });

    private static void Complete(OpenApiSchema schema, OpenApiSchemaTransformerContext context)
    {
        // The fields are nullable in C#, to tell a missing one apart from a zero, but sending null is an error.
        if (context.JsonTypeInfo.Type == typeof(ProcessPaymentRequest))
        {
            foreach (var field in schema.Properties!.Values.Cast<OpenApiSchema>())
            {
                field.Type = field.Type!.Value & ~JsonSchemaType.Null;
            }
        }

        // Error responses carry these as extensions, which have no C# property to read.
        if (context.JsonTypeInfo.Type == typeof(ProblemDetails))
        {
            schema.Properties!["request_id"] = Text("Quote this to support. It is the id of the request's trace.");
            schema.Properties["error_type"] = Text("request_invalid or processing_error.");
            schema.Properties["error_codes"] = new OpenApiSchema
            {
                Type = JsonSchemaType.Array,
                Items = new OpenApiSchema { Type = JsonSchemaType.String },
                Description = "Every reason for the error, such as card_number_invalid or bank_unavailable."
            };
            schema.Properties["payment_status"] = Text("Rejected, if the payment details were invalid.");
        }
    }

    private static OpenApiSchema Text(string description) =>
        new() { Type = JsonSchemaType.String, Description = description };
}