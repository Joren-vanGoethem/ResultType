using JV.ResultUtilities.Exceptions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace JV.ResultUtilities.AspNetCore;

/// <summary>
/// Sees every failure the package answers, after the answer is written: to write an audit row, count a metric
/// or raise an alert. Every registered observer runs, in registration order, once per answered failure: a thrown
/// <see cref="ResultException"/> (<see cref="ResultExceptionHandler"/>), <see cref="ResultHttpResultExtensions.ToProblemResult"/>,
/// <c>WithResultValidation()</c>, <see cref="ResultControllerExtensions.ResultProblem"/>, an exception type listed with
/// <see cref="ResultProblemDetailsOptions.MapException{TException}"/>, and any other exception when
/// <see cref="ResultProblemDetailsOptions.HandleUnexpectedExceptions"/> is on. An exception the handler leaves to the
/// framework is not observed. Observers are resolved from <see cref="HttpContext.RequestServices"/>, so a scoped
/// observer and scoped dependencies work; register one with
/// <see cref="ResultServiceCollectionExtensions.AddResultFailureObserver{TObserver}"/>.
/// <para>
/// An observer sees the final body: it runs after every <see cref="IResultProblemDetailsEnricher"/>, after
/// <see cref="ProblemDetailsOptions.CustomizeProblemDetails"/> and after the response is written, so it cannot
/// change the answer. An observer that throws is logged at <c>Error</c> under the
/// <c>JV.ResultUtilities.AspNetCore.IResultFailureObserver</c> category and the next observer still runs: a failed
/// audit write never turns a 400 into a 500 or aborts a response that is already on the wire.
/// </para>
/// </summary>
public interface IResultFailureObserver
{
    /// <summary>Observes one answered failure; <paramref name="cancellationToken"/> is <see cref="HttpContext.RequestAborted"/>.</summary>
    ValueTask OnFailureAsync(ResultFailureContext context, CancellationToken cancellationToken);
}

/// <summary>What answered a failure an <see cref="IResultFailureObserver"/> sees.</summary>
public enum ResultFailureKind
{
    /// <summary>A failed <see cref="ResultType"/>, thrown as a <see cref="ResultException"/> or returned.</summary>
    ResultFailure,

    /// <summary>An exception type listed with <see cref="ResultProblemDetailsOptions.MapException{TException}"/>.</summary>
    MappedException,

    /// <summary>Any other exception, answered because <see cref="ResultProblemDetailsOptions.HandleUnexpectedExceptions"/> is on.</summary>
    UnexpectedException,
}

/// <summary>What an <see cref="IResultFailureObserver"/> sees about the failure it observes.</summary>
public sealed class ResultFailureContext
{
    internal ResultFailureContext(
        HttpContext httpContext, ResultFailureKind kind, ResultType? failure, Exception? exception, ProblemDetails problemDetails)
    {
        HttpContext = httpContext;
        Kind = kind;
        Failure = failure;
        Exception = exception;
        ProblemDetails = problemDetails;
    }

    /// <summary>The request that was answered.</summary>
    public HttpContext HttpContext { get; }

    /// <summary>What answered the failure: a Result failure, a mapped exception or an unexpected exception.</summary>
    public ResultFailureKind Kind { get; }

    /// <summary>
    /// The failed result the body answers; on the thrown path, the exception's messages. <c>null</c> for a
    /// <see cref="ResultFailureKind.MappedException"/> or an <see cref="ResultFailureKind.UnexpectedException"/>.
    /// </summary>
    public ResultType? Failure { get; }

    /// <summary>
    /// The exception that was answered; <c>null</c> when the failure was returned, not thrown. Its message never
    /// reaches the client for a mapped or unexpected exception; keep it out of anything an observer exposes too.
    /// </summary>
    public Exception? Exception { get; }

    /// <summary>The body as it was written, after enrichers and <c>CustomizeProblemDetails</c>.</summary>
    public ProblemDetails ProblemDetails { get; }
}
