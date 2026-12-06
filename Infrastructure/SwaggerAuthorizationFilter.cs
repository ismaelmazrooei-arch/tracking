using Microsoft.AspNetCore.Authorization;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace VisitorTracking.Api.Infrastructure;

public sealed class SwaggerAuthorizationFilter : IOperationFilter, IDocumentFilter
{
    public const string SchemeName = "Bearer";

    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var metadata = context.ApiDescription.ActionDescriptor.EndpointMetadata;
        if (metadata.OfType<IAllowAnonymous>().Any() || !metadata.OfType<IAuthorizeData>().Any())
            return;

        operation.Security =
        [
            new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(SchemeName)] = [] }
        ];
    }

    public void Apply(OpenApiDocument document, DocumentFilterContext context)
    {
        foreach (var path in document.Paths.Values)
        {
            if (path.Operations is null)
                continue;

            foreach (var operation in path.Operations.Values)
            {
                foreach (var requirement in operation.Security ?? [])
                {
                    var bearer = requirement.Keys.FirstOrDefault(reference => reference.Reference.Id == SchemeName);
                    if (bearer is not null && requirement.Remove(bearer, out var scopes))
                        requirement.Add(new OpenApiSecuritySchemeReference(SchemeName, document), scopes);
                }
            }
        }
    }
}
