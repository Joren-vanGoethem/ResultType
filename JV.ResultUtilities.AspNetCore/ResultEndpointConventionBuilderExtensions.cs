using JV.ResultUtilities.Validation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace JV.ResultUtilities.AspNetCore;

public static class ResultEndpointConventionBuilderExtensions
{
    /// <summary>
    /// Validates minimal API endpoints the way <see cref="ValidateModelFilter"/> validates MVC actions:
    /// before the handler runs, each argument whose runtime type has a registered <see cref="IValidator"/>
    /// is validated with <see cref="HttpContext.RequestAborted"/>. The first failure answers with the
    /// problem body <see cref="ResultExceptionHandler"/> writes for it — through
    /// <see cref="ResultProblemHttpResult"/>, so nothing is thrown — and the handler does not run.
    /// <para>
    /// Works on one endpoint (<c>app.MapPost(…).WithResultValidation()</c>) and on a route group
    /// (<c>app.MapGroup("/users").WithResultValidation()</c>). Validators are read once per endpoint from
    /// the application services, so register them with <c>AddResultValidation</c> or
    /// <c>AddResultValidator&lt;T&gt;</c>, and register <c>AddResultProblemDetails</c> for the body. The
    /// endpoint is described in OpenAPI as answering 400 with a <see cref="ResultProblemDetails"/>.
    /// </para>
    /// </summary>
    public static TBuilder WithResultValidation<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.AddEndpointFilterFactory(CreateValidationFilter);
        builder.WithMetadata(ResultProblemHttpResult.CreateResponseMetadata());
        return builder;
    }

    private static EndpointFilterDelegate CreateValidationFilter(
        EndpointFilterFactoryContext factoryContext, EndpointFilterDelegate next)
    {
        var validation = new ArgumentValidation(factoryContext.ApplicationServices.GetServices<IValidator>());

        return async invocationContext =>
        {
            var failure = await validation.FindFailureAsync(
                invocationContext.Arguments, invocationContext.HttpContext.RequestAborted);

            if (failure is not null)
                return failure.ToProblemResult();

            return await next(invocationContext);
        };
    }
}
