using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace JV.ResultUtilities.AspNetCore;

/// <summary>
/// Chains <see cref="ResultProblemTraceId.Restore"/> in front of the host's own
/// <see cref="ProblemDetailsOptions.CustomizeProblemDetails"/>. A post-configure step runs after every
/// <c>Configure</c>, so the host's callback is kept whether it was registered before or after
/// <c>AddResultProblemDetails</c>, and it still runs last, free to change <c>traceId</c> itself.
/// </summary>
internal sealed class ResultProblemDetailsTraceIdSetup : IPostConfigureOptions<ProblemDetailsOptions>
{
    public void PostConfigure(string? name, ProblemDetailsOptions options)
    {
        var host = options.CustomizeProblemDetails;
        options.CustomizeProblemDetails = context =>
        {
            ResultProblemTraceId.Restore(context);
            host?.Invoke(context);
        };
    }
}
