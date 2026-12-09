using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace JV.ResultUtilities.AspNetCore;

/// <summary>
/// Owns the <c>traceId</c> of the problem bodies this package produces. ASP.NET Core's default
/// <see cref="IProblemDetailsWriter"/> overwrites <c>traceId</c> with <see cref="Activity.Id"/> (the
/// <c>traceparent</c>) just before it runs <see cref="ProblemDetailsOptions.CustomizeProblemDetails"/>, so
/// the value is remembered per <see cref="ProblemDetails"/> instance and put back from that callback. A
/// problem body this package did not produce, such as the framework's own 500, is never in the table.
/// </summary>
internal static class ResultProblemTraceId
{
    private const string ExtensionName = "traceId";

    // Keyed by instance and weak, so an entry lives exactly as long as the problem body it describes.
    private static readonly ConditionalWeakTable<ProblemDetails, string> Produced = new();

    /// <summary>Sets <c>traceId</c> on <paramref name="problem"/> and remembers it for <see cref="Restore"/>.</summary>
    internal static void Stamp(HttpContext httpContext, ProblemDetails problem, ResultTraceIdFormat format)
    {
        var traceId = Resolve(httpContext, format);
        problem.Extensions[ExtensionName] = traceId;
        Produced.AddOrUpdate(problem, traceId);
    }

    /// <summary>The <c>CustomizeProblemDetails</c> step: puts back the <c>traceId</c> of a body this package produced.</summary>
    internal static void Restore(ProblemDetailsContext context)
    {
        if (Produced.TryGetValue(context.ProblemDetails, out var traceId))
            context.ProblemDetails.Extensions[ExtensionName] = traceId;
    }

    /// <summary>Writes the remembered <c>traceId</c> of <paramref name="problem"/> to <paramref name="headerName"/>, when one is configured.</summary>
    internal static void WriteHeader(HttpContext httpContext, ProblemDetails problem, string? headerName)
    {
        if (string.IsNullOrEmpty(headerName) || httpContext.Response.HasStarted)
            return;

        if (Produced.TryGetValue(problem, out var traceId))
            httpContext.Response.Headers[headerName] = traceId;
    }

    /// <summary>As <see cref="WriteHeader(HttpContext, ProblemDetails, string?)"/>, with the header the request's <see cref="ResultProblemDetailsOptions"/> name.</summary>
    internal static void WriteHeader(HttpContext httpContext, ProblemDetails problem)
    {
        var options = httpContext.RequestServices.GetRequiredService<IOptions<ResultProblemDetailsOptions>>();
        WriteHeader(httpContext, problem, options.Value.TraceIdResponseHeader);
    }

    private static string Resolve(HttpContext httpContext, ResultTraceIdFormat format)
    {
        var activity = Activity.Current;
        if (activity is null)
            return httpContext.TraceIdentifier;

        return format switch
        {
            ResultTraceIdFormat.TraceId when activity.IdFormat == ActivityIdFormat.W3C => activity.TraceId.ToHexString(),
            ResultTraceIdFormat.TraceId => httpContext.TraceIdentifier,
            ResultTraceIdFormat.TraceParent => activity.Id ?? httpContext.TraceIdentifier,
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Unknown ResultTraceIdFormat."),
        };
    }
}
