using JV.ResultUtilities.Exceptions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace JV.ResultUtilities.AspNetCore;

// Inside JV.ResultUtilities.* the bare name resolves to the ValidationMessage *namespace*; an alias
// declared inside this namespace takes precedence and restores the type.
using ValidationMessage = JV.ResultUtilities.ValidationMessage.ValidationMessage;

/// <summary>
/// Adds to the problem body of a handled failure what key metadata cannot say: a tenant id, a documentation
/// link, a header computed from a service. Every registered enricher runs, in registration order, once per
/// failure the package answers: a thrown <see cref="ResultException"/> (<see cref="ResultExceptionHandler"/>),
/// <see cref="ResultHttpResultExtensions.ToProblemResult"/>, <c>WithResultValidation()</c> and
/// <see cref="ResultControllerExtensions.ResultProblem"/>. Enrichers are resolved from
/// <see cref="HttpContext.RequestServices"/>, so a scoped enricher and scoped dependencies work; register one
/// with <see cref="ResultServiceCollectionExtensions.AddResultProblemDetailsEnricher{TEnricher}"/>. An exception
/// answered through <see cref="ResultProblemDetailsOptions.MapException{TException}"/> or
/// <see cref="ResultProblemDetailsOptions.HandleUnexpectedExceptions"/> carries no Result failure and runs no enricher;
/// <see cref="IResultFailureObserver"/> sees those.
/// <para>
/// An enricher runs after the body is built and the key's declared headers are set, and before the status and
/// the body are written, so it can change the body, the status and the headers. It does not run for
/// <see cref="IResultProblemDetailsFactory.Create"/> or <see cref="ResultExceptionHandler.Build"/>, which only
/// build a body.
/// </para>
/// </summary>
public interface IResultProblemDetailsEnricher
{
    /// <summary>Changes <see cref="ResultProblemEnrichmentContext.ProblemDetails"/> or the response before it is written.</summary>
    ValueTask EnrichAsync(ResultProblemEnrichmentContext context, CancellationToken cancellationToken);
}

/// <summary>What an <see cref="IResultProblemDetailsEnricher"/> sees about the failure it enriches.</summary>
public sealed class ResultProblemEnrichmentContext
{
    internal ResultProblemEnrichmentContext(
        HttpContext httpContext, ResultType failure, Exception? exception, ProblemDetails problemDetails, ValidationMessage? selectedMessage)
    {
        HttpContext = httpContext;
        Failure = failure;
        Exception = exception;
        ProblemDetails = problemDetails;
        SelectedMessage = selectedMessage;
    }

    /// <summary>The request being answered.</summary>
    public HttpContext HttpContext { get; }

    /// <summary>The failed result the body answers; on the thrown path, the exception's messages.</summary>
    public ResultType Failure { get; }

    /// <summary>The thrown <see cref="ResultException"/>; <c>null</c> when the failure was returned, not thrown.</summary>
    public Exception? Exception { get; }

    /// <summary>The body about to be written. Changes to it, including <see cref="ProblemDetails.Status"/>, reach the response.</summary>
    public ProblemDetails ProblemDetails { get; }

    /// <summary>
    /// The message that decided the status (<see cref="ResultProblemDetailsOptions.SelectMessage"/>), whose code and
    /// headers the response carries.
    /// </summary>
    public ValidationMessage? SelectedMessage { get; }
}
