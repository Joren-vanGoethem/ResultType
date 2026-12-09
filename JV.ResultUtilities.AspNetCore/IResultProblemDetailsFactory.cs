using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace JV.ResultUtilities.AspNetCore;

/// <summary>
/// Builds the RFC 9457 problem body for a failed <see cref="ResultType"/>. <see cref="ResultExceptionHandler"/>,
/// <see cref="ResultHttpResultExtensions.ToProblemResult"/>,
/// <see cref="ResultEndpointConventionBuilderExtensions.WithResultValidation{TBuilder}"/> and
/// <see cref="ResultControllerExtensions.ResultProblem"/> all build their body through this interface, so a
/// thrown failure and a returned one cannot drift apart. <c>AddResultProblemDetails</c> registers
/// <see cref="ResultProblemDetailsFactory"/> for it; register your own implementation, before or after that
/// call, to change the body on every path at once. To add to the default body, inject
/// <see cref="ResultProblemDetailsFactory"/> into your implementation and decorate its result.
/// </summary>
public interface IResultProblemDetailsFactory
{
    /// <summary>
    /// Builds the problem body for <paramref name="failure"/> without writing it: the status from the failing
    /// keys, the translated messages as <c>detail</c>, and the <c>errors</c> and <c>validation</c> extensions.
    /// </summary>
    /// <param name="httpContext">The request the body answers; <c>instance</c>, <c>traceId</c> and <c>requestId</c> come from it.</param>
    /// <param name="failure">The failed result.</param>
    /// <param name="statusCode">
    /// The status to answer with instead of the one the keys select; <c>type</c> and <c>title</c> follow it.
    /// <c>null</c> keeps the status the keys select.
    /// </param>
    ProblemDetails Create(HttpContext httpContext, ResultType failure, int? statusCode = null);
}
