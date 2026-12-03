using Microsoft.OpenApi;
using SmartPantry.ExternalProductCatalog;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace SmartPantry.RateLimiting;

public class ExternalCatalogRateLimitSwaggerOperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var relativePath = "/" + (context.ApiDescription.RelativePath ?? string.Empty).TrimStart('/');
        var decision = ExternalCatalogRateLimitResolver.Resolve(relativePath, userId: "swagger", remoteIp: null);

        if (!decision.IsRateLimited)
        {
            return;
        }

        operation.Responses ??= new OpenApiResponses();
        operation.Responses.TryAdd("429", new OpenApiResponse
        {
            Description = "Too Many Requests — Se superó el límite de consultas por minuto al catálogo externo."
        });
    }
}
