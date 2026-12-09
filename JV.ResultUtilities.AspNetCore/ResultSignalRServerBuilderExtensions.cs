using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace JV.ResultUtilities.AspNetCore;

public static class ResultSignalRServerBuilderExtensions
{
    /// <summary>
    /// Installs <see cref="ResultHubFilter"/> as a global hub filter, once, so a <c>ResultException</c> thrown
    /// by any hub method reaches the client as a <see cref="HubException"/> with the translated messages:
    /// <c>builder.Services.AddSignalR().AddResultHubFilter();</c>. Uses the
    /// <see cref="IResultMessageTranslator"/> <c>AddResultProblemDetails</c> registers, and registers the
    /// <see cref="KeyResultMessageTranslator"/> fallback with <c>TryAdd</c> when there is none.
    /// </summary>
    public static ISignalRServerBuilder AddResultHubFilter(
        this ISignalRServerBuilder builder,
        Action<ResultHubFilterOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var services = builder.Services;
        services.AddOptions<ResultHubFilterOptions>();
        if (configure != null) services.Configure(configure);

        // HubOptions keeps its filter list internal, so the filter's own registration marks it as installed.
        if (services.Any(d => d.ServiceType == typeof(ResultHubFilter)))
            return builder;

        services.TryAddSingleton<IResultMessageTranslator, KeyResultMessageTranslator>();
        services.AddSingleton<ResultHubFilter>();
        services.Configure<HubOptions>(options => options.AddFilter<ResultHubFilter>());
        return builder;
    }
}
