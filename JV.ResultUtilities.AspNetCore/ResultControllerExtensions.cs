using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace JV.ResultUtilities.AspNetCore;

public static class ResultControllerExtensions
{
    /// <summary>
    /// Answers a failed result from a controller with the problem body <see cref="ResultExceptionHandler"/>
    /// writes for it, without throwing: <c>return result.IsSuccessful ? Ok(value) : this.ResultProblem(result);</c>.
    /// The body comes from the registered <see cref="IResultProblemDetailsFactory"/>, so
    /// <c>AddResultProblemDetails</c> must be registered.
    /// <para>
    /// The <see cref="ObjectResult"/> carries the body's status and goes through MVC's output formatters as
    /// <c>application/problem+json</c>. Like <see cref="ControllerBase.Problem(string, string, int?, string, string)"/>,
    /// it runs <see cref="ProblemDetailsOptions.CustomizeProblemDetails"/> when it is created, with no
    /// <see cref="ProblemDetailsContext.Exception"/>. The headers the deciding key declares,
    /// <see cref="ResultProblemDetailsOptions.TraceIdResponseHeader"/> and every <see cref="IResultProblemDetailsEnricher"/>
    /// are applied when the result executes, and every <see cref="IResultFailureObserver"/> runs after it is written.
    /// </para>
    /// </summary>
    /// <param name="controller">The controller answering the request.</param>
    /// <param name="failure">The failed result.</param>
    /// <param name="statusCode">The status to answer with instead of the one the keys select; <c>null</c> keeps theirs.</param>
    /// <exception cref="InvalidOperationException"><paramref name="failure"/> is successful; there is no problem to answer.</exception>
    public static ObjectResult ResultProblem(this ControllerBase controller, ResultType failure, int? statusCode = null)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(failure);

        if (failure.IsSuccessful)
            throw new InvalidOperationException("ResultProblem needs a failed result; this result is successful.");

        var httpContext = controller.HttpContext;
        var services = httpContext.RequestServices;
        var problem = services.GetRequiredService<IResultProblemDetailsFactory>().Create(httpContext, failure, statusCode);

        // MVC's formatters never run CustomizeProblemDetails; ControllerBase.Problem() runs it here, on creation, too.
        var customize = services.GetService<IOptions<ProblemDetailsOptions>>()?.Value.CustomizeProblemDetails;
        customize?.Invoke(new ProblemDetailsContext { HttpContext = httpContext, ProblemDetails = problem });

        return new ResultProblemObjectResult(problem, failure);
    }

    /// <summary>
    /// Writes the declared headers and the trace id header, and runs the enrichers and the observers, when it
    /// executes, so a result a filter replaces leaves no header behind and runs no enricher or observer.
    /// </summary>
    private sealed class ResultProblemObjectResult : ObjectResult
    {
        private readonly ResultType _failure;

        public ResultProblemObjectResult(ProblemDetails problem, ResultType failure)
            : base(problem)
        {
            StatusCode = problem.Status;
            _failure = failure;
        }

        public override async Task ExecuteResultAsync(ActionContext context)
        {
            ArgumentNullException.ThrowIfNull(context);

            // A filter that replaced the value with something else left no problem to prepare or observe.
            if (Value is not ProblemDetails problem)
            {
                await base.ExecuteResultAsync(context);
                return;
            }

            var answered = await PrepareAsync(context.HttpContext, problem);
            await base.ExecuteResultAsync(context);
            await ResultProblemResponse.NotifyAsync(answered, context.HttpContext.RequestAborted);
        }

        private async Task<ResultProblemEnrichmentContext> PrepareAsync(HttpContext httpContext, ProblemDetails problem)
        {
            var options = httpContext.RequestServices.GetRequiredService<IOptions<ResultProblemDetailsOptions>>().Value;
            var answered = ResultProblemResponse.Describe(httpContext, options, _failure, exception: null, problem);
            await ResultProblemResponse.ApplyAsync(answered, httpContext.RequestAborted);
            StatusCode = problem.Status;
            ResultProblemTraceId.WriteHeader(httpContext, problem, options.TraceIdResponseHeader);
            return answered;
        }
    }
}
