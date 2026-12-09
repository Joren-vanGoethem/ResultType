using JV.ResultUtilities.Extensions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace JV.ResultUtilities.AspNetCore;

// Inside JV.ResultUtilities.* the bare name resolves to the ValidationMessage *namespace*; an alias
// declared inside this namespace takes precedence and restores the type.
using ValidationMessage = JV.ResultUtilities.ValidationMessage.ValidationMessage;

/// <summary>
/// The steps every answer path takes around writing a problem body: before it, the declared headers of the
/// message that decided the status, then every <see cref="IResultProblemDetailsEnricher"/>; after it, every
/// <see cref="IResultFailureObserver"/>. The handler, <see cref="ResultProblemHttpResult"/> and the controller
/// result share it, so the thrown and returned paths carry the same headers and run the same enrichers and
/// observers once each.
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

    /// <summary>Notifies the observers of a Result failure, thrown or returned, once its answer is written.</summary>
    internal static ValueTask NotifyAsync(ResultProblemEnrichmentContext answered, CancellationToken cancellationToken) =>
        NotifyAsync(new ResultFailureContext(answered.HttpContext, ResultFailureKind.ResultFailure, answered.Failure,
            answered.Exception, answered.ProblemDetails), cancellationToken);

    /// <summary>Runs every registered observer once, in order; one that throws is logged and the rest still run.</summary>
    internal static async ValueTask NotifyAsync(ResultFailureContext context, CancellationToken cancellationToken)
    {
        var services = context.HttpContext.RequestServices;
        var observers = services?.GetServices<IResultFailureObserver>() ?? [];

        // In order and one at a time, as the enrichers run.
        foreach (var observer in observers)
        {
            try
            {
                await observer.OnFailureAsync(context, cancellationToken);
            }
            // The answer is already written; an observer's failure must not change or abort it. See IResultFailureObserver.
            catch (Exception exception)
            {
                LogObserverFailure(services, context, observer, exception, cancellationToken);
            }
        }
    }

    private static void LogObserverFailure(
        IServiceProvider? services, ResultFailureContext context, IResultFailureObserver observer, Exception exception,
        CancellationToken cancellationToken)
    {
        var logger = services?.GetService<ILoggerFactory>()?.CreateLogger(typeof(IResultFailureObserver).FullName!)
                     ?? NullLogger.Instance;
        // A client that went away cancels the token; that is not a fault of the observer.
        var level = exception is OperationCanceledException && cancellationToken.IsCancellationRequested ? LogLevel.Debug : LogLevel.Error;
        logger.Log(level, exception,
            "Failure observer {ObserverType} threw while observing {Method} {Path} answered with {StatusCode}",
            observer.GetType().FullName, context.HttpContext.Request.Method, context.HttpContext.Request.Path,
            context.ProblemDetails.Status);
    }

    private static void WriteDeclaredHeaders(HttpContext httpContext, ValidationMessage? selected)
    {
        if (selected is null || httpContext.Response.HasStarted)
            return;

        foreach (var (name, value) in selected.ResolveResponseHeaders())
            httpContext.Response.Headers[name] = value;
    }
}
