using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace JV.ResultUtilities.AspNetCore;

/// <summary>
/// An <see cref="IResult"/> that answers a failed <see cref="ResultType"/> with the problem body
/// <see cref="ResultExceptionHandler"/> builds for the same failure, without throwing. The body comes from
/// <see cref="IResultProblemDetailsFactory"/> and is written through <see cref="IProblemDetailsService"/>,
/// so <c>AddResultProblemDetails</c> must be registered. Create it with
/// <see cref="ResultHttpResultExtensions.ToProblemResult"/>; use the type in a <c>Results&lt;…&gt;</c>
/// union to document the response in OpenAPI.
/// <para>
/// Three things differ from the thrown path: the rejection is logged under the
/// <see cref="ResultProblemDetailsFactory"/> category, <see cref="ProblemDetailsContext.Exception"/> is
/// <c>null</c> for <c>CustomizeProblemDetails</c> and problem-details writers, and when no writer accepts
/// the request's <c>Accept</c> header the body is still written as JSON, as <see cref="ProblemHttpResult"/>
/// does, where the exception handler answers with the status and an empty body.
/// </para>
/// </summary>
public sealed class ResultProblemHttpResult : IResult, IContentTypeHttpResult, IEndpointMetadataProvider
{
    internal ResultProblemHttpResult(ResultType failure)
    {
        Failure = failure;
    }

    /// <summary>The failed result this response answers.</summary>
    public ResultType Failure { get; }

    /// <summary>Always <c>application/problem+json</c>.</summary>
    public string ContentType => ResultProblemResponseMetadata.ContentType;

    /// <summary>
    /// Builds the body for the current request, sets the headers the deciding key declares, runs every
    /// <see cref="IResultProblemDetailsEnricher"/>, then writes the body the way <see cref="ProblemHttpResult"/>
    /// does: status from the body, through <see cref="IProblemDetailsService"/>, JSON as the fallback. Then every
    /// <see cref="IResultFailureObserver"/> sees the written body.
    /// </summary>
    public async Task ExecuteAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        var services = httpContext.RequestServices;
        var problem = services.GetRequiredService<IResultProblemDetailsFactory>().Create(httpContext, Failure);
        var options = services.GetRequiredService<IOptions<ResultProblemDetailsOptions>>().Value;
        var answered = ResultProblemResponse.Describe(httpContext, options, Failure, exception: null, problem);
        await ResultProblemResponse.ApplyAsync(answered, httpContext.RequestAborted);
        ResultProblemTraceId.WriteHeader(httpContext, problem, options.TraceIdResponseHeader);

        await TypedResults.Problem(problem).ExecuteAsync(httpContext);
        await ResultProblemResponse.NotifyAsync(answered, httpContext.RequestAborted);
    }

    /// <summary>
    /// Describes the response as a <see cref="ResultProblemDetails"/> with
    /// <see cref="ResultProblemDetailsOptions.DefaultStatusCode"/>. A key that declares its own status
    /// (<c>WithHttpStatus(404)</c>) still answers with that status; add <c>.ProducesProblem(404)</c> to
    /// the endpoint when the document should list it.
    /// </summary>
    public static void PopulateMetadata(MethodInfo method, EndpointBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Metadata.Add(ResultProblemResponseMetadata.Create(builder.ApplicationServices));
    }
}
