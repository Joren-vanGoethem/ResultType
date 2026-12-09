using JV.ResultUtilities.Extensions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace JV.ResultUtilities.AspNetCore;

// Inside JV.ResultUtilities.* the bare name resolves to the ValidationMessage *namespace*; an alias
// declared inside this namespace takes precedence and restores the type.
using ValidationMessage = JV.ResultUtilities.ValidationMessage.ValidationMessage;

/// <summary>
/// The steps every answer path takes between building a problem body and writing it: the declared headers of
/// the message that decided the status, then every <see cref="IResultProblemDetailsEnricher"/>. The handler,
/// <see cref="ResultProblemHttpResult"/> and the controller result share it, so the thrown and returned paths
/// carry the same headers and run the same enrichers once each.
/// </summary>
internal static class ResultProblemResponse
{
    /// <summary>
    /// Describes the failure being answered, with the message that decided <paramref name="problem"/>'s status. A
    /// body without a status (a custom factory's) uses the status the keys select.
    /// </summary>
    internal static ResultProblemEnrichmentContext Describe(
        HttpContext httpContext, ResultProblemDetailsOptions options, ResultType failure, Exception? exception, ProblemDetails problem)
    {
        var messages = failure.ValidationMessages;
        var status = problem.Status ?? options.SelectStatus(messages);
        return new ResultProblemEnrichmentContext(httpContext, failure, exception, problem, options.SelectMessage(messages, status));
    }

    /// <summary>Sets the selected message's declared headers, then runs the registered enrichers in order.</summary>
    internal static async ValueTask ApplyAsync(ResultProblemEnrichmentContext context, CancellationToken cancellationToken)
    {
        WriteDeclaredHeaders(context.HttpContext, context.SelectedMessage);

        var enrichers = context.HttpContext.RequestServices?.GetServices<IResultProblemDetailsEnricher>() ?? [];
        // In order and one at a time, on purpose: a later enricher sees what an earlier one wrote.
        foreach (var enricher in enrichers)
            await enricher.EnrichAsync(context, cancellationToken);
    }

    private static void WriteDeclaredHeaders(HttpContext httpContext, ValidationMessage? selected)
    {
        if (selected is null || httpContext.Response.HasStarted)
            return;

        foreach (var (name, value) in selected.ResolveResponseHeaders())
            httpContext.Response.Headers[name] = value;
    }
}
