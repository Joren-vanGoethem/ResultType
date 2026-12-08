using System.Reflection;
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
    /// is validated with <see cref="HttpContext.RequestAborted"/>, in parameter order. The first failure
    /// answers with the problem body <see cref="ResultProblemDetailsFactory"/> builds — through
    /// <see cref="ResultProblemHttpResult"/>, so nothing is thrown — and the handler does not run.
    /// <para>
    /// Works on one endpoint (<c>app.MapPost(…).WithResultValidation()</c>) and on a route group
    /// (<c>app.MapGroup("/users").WithResultValidation()</c>). Validators come from
    /// <see cref="HttpContext.RequestServices"/> on every request, so scoped validators and validators with
    /// scoped dependencies work. An endpoint gets the filter, and an OpenAPI response for
    /// <see cref="ResultProblemDetails"/> with <see cref="ResultProblemDetailsOptions.DefaultStatusCode"/>,
    /// only when one of its handler parameters can receive a validated type; other endpoints in a group
    /// are left alone. Register <c>AddResultProblemDetails</c> for the body.
    /// </para>
    /// </summary>
    public static TBuilder WithResultValidation<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);

        var validatedTypes = new ValidatedTypes();
        builder.Add(endpoint => DescribeProblemResponse(endpoint, validatedTypes));
        builder.AddEndpointFilterFactory((context, next) => CreateValidationFilter(context, next, validatedTypes));
        return builder;
    }

    private static void DescribeProblemResponse(EndpointBuilder endpoint, ValidatedTypes validatedTypes)
    {
        var handler = endpoint.Metadata.OfType<MethodInfo>().FirstOrDefault();
        if (handler is null || !validatedTypes.AnyAcceptedBy(handler, endpoint.ApplicationServices))
            return;

        endpoint.Metadata.Add(ResultProblemResponseMetadata.Create(endpoint.ApplicationServices));
    }

    private static EndpointFilterDelegate CreateValidationFilter(
        EndpointFilterFactoryContext factoryContext, EndpointFilterDelegate next, ValidatedTypes validatedTypes)
    {
        if (!validatedTypes.AnyAcceptedBy(factoryContext.MethodInfo, factoryContext.ApplicationServices))
            return next;

        return async invocationContext =>
        {
            var httpContext = invocationContext.HttpContext;
            var validation = new ArgumentValidation(httpContext.RequestServices.GetServices<IValidator>());
            var failure = await validation.FindFailureAsync(invocationContext.Arguments, httpContext.RequestAborted);

            if (failure is not null)
                return failure.ToProblemResult();

            return await next(invocationContext);
        };
    }
}
