using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace JV.ResultUtilities.AspNetCore;

/// <summary>
/// The OpenAPI description of a problem answer: <see cref="ResultProblemDetails"/> as
/// <c>application/problem+json</c> with <see cref="ResultProblemDetailsOptions.DefaultStatusCode"/>.
/// A key that declares its own status still answers with it; the endpoint lists that with
/// <c>ProducesProblem(…)</c>.
/// </summary>
internal static class ResultProblemResponseMetadata
{
    public const string ContentType = "application/problem+json";

    public static IProducesResponseTypeMetadata Create(IServiceProvider applicationServices)
    {
        var options = applicationServices.GetService<IOptions<ResultProblemDetailsOptions>>();
        var status = options?.Value.DefaultStatusCode ?? StatusCodes.Status400BadRequest;

        return new ProducesResponseTypeMetadata(status, typeof(ResultProblemDetails), [ContentType]);
    }
}
