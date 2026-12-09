using System.Diagnostics;
using JV.ResultUtilities.Exceptions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace JV.ResultUtilities.AspNetCore;

/// <summary>
/// Answers a thrown <see cref="ResultException"/> with an RFC 9457 problem body whose status comes from
/// the failing keys, whose <c>detail</c> is the translated messages, and whose <c>errors</c> and
/// <c>validation</c> extensions carry the structured form. The body comes from the registered
/// <see cref="IResultProblemDetailsFactory"/>, the same builder a minimal API endpoint uses through
/// <see cref="ResultHttpResultExtensions.ToProblemResult"/> and a controller through
/// <see cref="ResultControllerExtensions.ResultProblem"/>. While that is the package's own
/// <see cref="ResultProblemDetailsFactory"/>, the rejection is logged under this handler's category.
/// <para>
/// By default it handles <see cref="ResultException"/> only and returns <c>false</c> for everything else, so the
/// framework's own exception handling (logging, metrics, the developer page, the default 500 problem
/// body that carries no exception message) stays in charge of genuine faults. Two opt-ins widen that. An exception
/// type listed with <see cref="ResultProblemDetailsOptions.MapException{TException}"/> answers with its mapped status,
/// and with <see cref="ResultProblemDetailsOptions.HandleUnexpectedExceptions"/> every other exception answers with
/// <see cref="ResultProblemDetailsOptions.UnexpectedExceptionStatus"/>. Both get the generic body (<c>type</c>,
/// <c>title</c>, <c>status</c>, <c>instance</c>, <c>traceId</c>, <c>requestId</c>), and the handler logs the
/// exception itself, with the trace id and the <c>traceparent</c>, because <c>UseExceptionHandler</c> does not log
/// an exception a handler answered. Enrichers do not run for them; <c>CustomizeProblemDetails</c> does. No exception
/// message reaches a client through this class. A request the client aborted is never answered: the middleware
/// sets 499 before any handler runs, and this handler returns <c>false</c> for one too.
/// </para>
/// <para>
/// A <see cref="ResultException"/> always counts as handled, whatever the client accepts. When no
/// <see cref="IProblemDetailsWriter"/> accepts the request, for example <c>Accept: text/html</c>, the
/// response carries the key's status and an empty body rather than JSON the client did not ask for.
/// Register an <see cref="IProblemDetailsWriter"/> that accepts the media type to give those clients a body.
/// The headers the deciding key declares (<c>WithResponseHeader</c>, <c>WithRetryAfter</c>) are on that response too.
/// </para>
/// <para>
/// The body carries the exception's <see cref="ResultException.Extensions"/>, and every registered
/// <see cref="IResultProblemDetailsEnricher"/> runs once before the status and the body are written.
/// Every <see cref="IResultFailureObserver"/> runs once after the body is written, for each exception this handler
/// answers.
/// </para>
/// </summary>
public sealed class ResultExceptionHandler(
    IProblemDetailsService problemDetailsService,
    IResultMessageTranslator translator,
    IOptions<ResultProblemDetailsOptions> options,
    ILogger<ResultExceptionHandler> logger) : IExceptionHandler
{
    private readonly ResultProblemDetailsFactory _factory = new(translator, options, logger);

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (exception is ResultException resultException)
        {
            await AnswerFailureAsync(httpContext, resultException, cancellationToken);
            return true;
        }

        if (IsClientAbort(httpContext, exception) || SelectAnswer(exception) is not { } selected)
            return false;

        await AnswerExceptionAsync(httpContext, exception, selected.Status, selected.Kind, cancellationToken);
        return true;
    }

    private async ValueTask AnswerFailureAsync(HttpContext httpContext, ResultException exception, CancellationToken cancellationToken)
    {
        var problem = Build(httpContext, exception);
        var failure = Result.Error(exception.ValidationMessages);
        var answered = ResultProblemResponse.Describe(httpContext, options.Value, failure, exception, problem);
        await ResultProblemResponse.ApplyAsync(answered, cancellationToken);
        await WriteAsync(httpContext, exception, problem);
        await ResultProblemResponse.NotifyAsync(answered, cancellationToken);
    }

    private async ValueTask AnswerExceptionAsync(
        HttpContext httpContext, Exception exception, int status, ResultFailureKind kind, CancellationToken cancellationToken)
    {
        var opts = options.Value;
        var problem = ResultProblemDetailsFactory.CreateGenericProblem(httpContext, status, opts);
        LogException(httpContext, exception, problem, opts);
        await WriteAsync(httpContext, exception, problem);
        await ResultProblemResponse.NotifyAsync(
            new ResultFailureContext(httpContext, kind, failure: null, exception, problem), cancellationToken);
    }

    private async ValueTask WriteAsync(HttpContext httpContext, Exception exception, ProblemDetails problem)
    {
        // ExceptionHandlerMiddleware has already set the response to 500, and the ProblemDetails writer
        // copies the response status into an unset ProblemDetails.Status — never the other way round.
        // Setting it here, after the enrichers, is what puts the chosen status on the wire.
        httpContext.Response.StatusCode = problem.Status ?? options.Value.DefaultStatusCode;
        ResultProblemTraceId.WriteHeader(httpContext, problem, options.Value.TraceIdResponseHeader);

        // The status is the answer and the body is for clients that accept it. When no writer accepts the
        // request (Accept: text/html), the response keeps the status and no body. Returning false here
        // would make ExceptionHandlerMiddleware log the failure at Error and turn a 404 into a 500.
        await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails = problem,
        });
    }

    // ExceptionHandlerMiddleware answers these with 499 before any handler runs; a direct caller gets the same refusal.
    private static bool IsClientAbort(HttpContext httpContext, Exception exception) =>
        exception is OperationCanceledException or IOException && httpContext.RequestAborted.IsCancellationRequested;

    private (int Status, ResultFailureKind Kind)? SelectAnswer(Exception exception)
    {
        var opts = options.Value;
        if (opts.TryResolveExceptionStatus(exception, out var mapped))
            return (mapped, ResultFailureKind.MappedException);

        if (!opts.HandleUnexpectedExceptions)
            return null;

        // The framework answers a malformed request with the exception's own 4xx; answering it keeps that status.
        var status = exception is BadHttpRequestException badRequest ? badRequest.StatusCode : opts.UnexpectedExceptionStatus;
        return (status, ResultFailureKind.UnexpectedException);
    }

    private void LogException(HttpContext httpContext, Exception exception, ProblemDetails problem, ResultProblemDetailsOptions opts)
    {
        var status = problem.Status ?? opts.UnexpectedExceptionStatus;
        var level = status >= 500 ? opts.UnexpectedExceptionLogLevel : opts.ValidationFailureLogLevel;
        logger.Log(level, exception,
            "Request {Method} {Path} failed with {ExceptionType}, answered with {StatusCode}; traceId {TraceId}, traceparent {TraceParent}, requestId {RequestId}",
            httpContext.Request.Method, httpContext.Request.Path, exception.GetType().FullName, status,
            problem.Extensions["traceId"], Activity.Current?.Id, httpContext.TraceIdentifier);
    }

    /// <summary>
    /// Builds the problem body without writing it, through the same <see cref="IResultProblemDetailsFactory"/>
    /// <see cref="TryHandleAsync"/> uses, and adds the exception's <see cref="ResultException.Extensions"/>. An
    /// extension never replaces a member the factory wrote. The declared headers and the
    /// <see cref="IResultProblemDetailsEnricher"/>s belong to answering a request, so only
    /// <see cref="TryHandleAsync"/> applies them. To answer a failure without throwing, use
    /// <see cref="ResultControllerExtensions.ResultProblem"/>, <see cref="ResultHttpResultExtensions.ToProblemResult"/>
    /// or <see cref="IResultProblemDetailsFactory.Create"/> instead.
    /// </summary>
    public ProblemDetails Build(HttpContext httpContext, ResultException exception)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(exception);

        var problem = FactoryFor(httpContext).Create(httpContext, Result.Error(exception.ValidationMessages));
        foreach (var (name, value) in exception.Extensions)
            problem.Extensions.TryAdd(name, value);

        return problem;
    }

    private IResultProblemDetailsFactory FactoryFor(HttpContext httpContext)
    {
        var registered = httpContext.RequestServices?.GetService<IResultProblemDetailsFactory>();

        // The package's own factory runs as the handler's instance, which logs under the handler's category.
        return registered is null or ResultProblemDetailsFactory ? _factory : registered;
    }
}
