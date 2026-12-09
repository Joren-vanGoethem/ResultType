using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;

namespace JV.ResultUtilities.AspNetCore;

public static class ResultProblemDetailsOpenApiServiceCollectionExtensions
{
    /// <summary>
    /// Adds <see cref="ResultProblemDetailsOperationTransformer"/> to every OpenAPI document <c>AddOpenApi()</c>
    /// registers, before or after this call, once: each 4xx and 5xx response without a body type, or with the plain
    /// <c>ProblemDetails</c>, is documented as <c>application/problem+json</c> with the
    /// <see cref="ResultProblemDetails"/> schema. Pair it with <c>AddResultProblemDetails</c>, which writes that
    /// body and adds the source-generated JSON metadata the schema is built from under Native AOT.
    /// </summary>
    public static IServiceCollection AddResultProblemDetailsOpenApi(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // OpenApiOptions keeps its transformer list private, so the transformer's own registration marks it as installed.
        if (services.Any(d => d.ServiceType == typeof(ResultProblemDetailsOperationTransformer)))
            return services;

        var transformer = new ResultProblemDetailsOperationTransformer();
        services.AddSingleton(transformer);
        services.ConfigureAll<OpenApiOptions>(options => options.AddOperationTransformer(transformer));
        return services;
    }
}
