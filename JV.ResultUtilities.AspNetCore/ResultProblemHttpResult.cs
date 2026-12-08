using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.Extensions.DependencyInjection;

namespace JV.ResultUtilities.AspNetCore;

/// <summary>
/// An <see cref="IResult"/> that answers a failed <see cref="ResultType"/> with the problem body
/// <see cref="ResultExceptionHandler"/> writes for the same failure, without throwing. The body comes from
/// <see cref="ResultProblemDetailsFactory"/> and is written through <see cref="IProblemDetailsService"/>,
/// so <c>AddResultProblemDetails</c> must be registered. Create it with
/// <see cref="ResultHttpResultExtensions.ToProblemResult"/>; use the type in a <c>Results&lt;…&gt;</c>
/// union to document the response in OpenAPI.
/// </summary>
public sealed class ResultProblemHttpResult : IResult, IContentTypeHttpResult, IEndpointMetadataProvider
{
    private const string ProblemContentType = "application/problem+json";

    internal ResultProblemHttpResult(ResultType failure)
    {
        Failure = failure;
    }

    /// <summary>The failed result this response answers.</summary>
    public ResultType Failure { get; }

    /// <summary>Always <c>application/problem+json</c>.</summary>
    public string ContentType => ProblemContentType;

    /// <summary>
    /// Builds the body for the current request, then writes it the way <see cref="ProblemHttpResult"/>
    /// does: status from the body, through <see cref="IProblemDetailsService"/>, JSON as the fallback.
    /// </summary>
    public Task ExecuteAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        var factory = httpContext.RequestServices.GetRequiredService<ResultProblemDetailsFactory>();
        var problem = factory.Create(httpContext, Failure.ValidationMessages);

        return TypedResults.Problem(problem).ExecuteAsync(httpContext);
    }

    /// <summary>
    /// Describes the response as a <see cref="ResultProblemDetails"/> with the default status, 400. A key
    /// that declares its own status (<c>WithHttpStatus(404)</c>) still answers with that status; add a
    /// <c>ProducesProblem</c> for it when the document should list it.
    /// </summary>
    public static void PopulateMetadata(MethodInfo method, EndpointBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Metadata.Add(CreateResponseMetadata());
    }

    internal static ProducesResponseTypeMetadata CreateResponseMetadata()
        => new(StatusCodes.Status400BadRequest, typeof(ResultProblemDetails), [ProblemContentType]);
}
