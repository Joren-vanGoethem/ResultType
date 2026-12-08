using JV.ResultUtilities.Exceptions;
using JV.ResultUtilities.Validation;
using Microsoft.AspNetCore.Mvc.Filters;

namespace JV.ResultUtilities.AspNetCore;

/// <summary>
/// Runs the registered <see cref="IValidator"/> for each action argument whose type has one, before
/// the action executes. A failure throws <see cref="ResultException"/>, which
/// <see cref="ResultExceptionHandler"/> turns into the same problem body a domain failure gets — so
/// request-shape errors and business-rule errors are one shape on the wire, and both are translated.
/// Validation receives <see cref="Microsoft.AspNetCore.Http.HttpContext.RequestAborted"/>, so asynchronous
/// rules stop when the client disconnects. Minimal API endpoints get the same validation, without the
/// exception, from <see cref="ResultEndpointConventionBuilderExtensions.WithResultValidation{TBuilder}"/>.
/// </summary>
public sealed class ValidateModelFilter(IEnumerable<IValidator> validators) : IAsyncActionFilter
{
    private readonly ArgumentValidation _validation = new(validators);

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var failure = await _validation.FindFailureAsync(
            context.ActionArguments.Values, context.HttpContext.RequestAborted);

        if (failure is not null)
            throw new ResultException(failure.ValidationMessages);

        await next();
    }
}
