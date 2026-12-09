using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using JV.ResultUtilities.Validation;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace JV.ResultUtilities.AspNetCore;

public static class ResultServiceCollectionExtensions
{
    private const string ScanningMessage =
        "Scans assemblies for IValidator types with reflection, and trimming can remove those types or their constructors. " +
        "In a trimmed or Native AOT app, register each validator with AddResultValidator<TValidator>() instead.";

    /// <summary>
    /// Registers <see cref="ResultExceptionHandler"/> (with <c>AddProblemDetails()</c>) and the
    /// <see cref="KeyResultMessageTranslator"/> fallback. Pair it with <c>app.UseExceptionHandler()</c>.
    /// Also registers <see cref="ResultProblemDetailsFactory"/>, as itself and as the
    /// <see cref="IResultProblemDetailsFactory"/> every answer path builds its body with (register your own
    /// implementation of the interface, before or after this call, to replace it), and appends source-generated JSON metadata
    /// for the <c>errors</c> and <c>validation</c> extensions to the HTTP JSON options, so the body
    /// serializes under Native AOT.
    /// Chains a step in front of <see cref="ProblemDetailsOptions.CustomizeProblemDetails"/> that puts back
    /// the <c>traceId</c> of this package's bodies after ASP.NET Core's writer replaces it; a callback the
    /// host sets, before or after this call, still runs after that step.
    /// Register your own <see cref="IResultMessageTranslator"/> with the generic overload, or before
    /// this call — the fallback is added with <c>TryAdd</c> and never replaces yours.
    /// </summary>
    public static IServiceCollection AddResultProblemDetails(
        this IServiceCollection services,
        Action<ResultProblemDetailsOptions>? configure = null)
    {
        services.AddProblemDetails();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPostConfigureOptions<ProblemDetailsOptions>, ResultProblemDetailsTraceIdSetup>());
        services.AddOptions<ResultProblemDetailsOptions>();
        if (configure != null) services.Configure(configure);
        services.TryAddSingleton<IResultMessageTranslator, KeyResultMessageTranslator>();
        services.TryAddSingleton<ResultProblemDetailsFactory>();
        services.TryAddSingleton<IResultProblemDetailsFactory>(sp => sp.GetRequiredService<ResultProblemDetailsFactory>());
        services.ConfigureHttpJsonOptions(json => ResultProblemDetailsJsonContext.AppendTo(json.SerializerOptions));
        services.AddExceptionHandler<ResultExceptionHandler>();
        return services;
    }

    /// <summary>Same as <see cref="AddResultProblemDetails(IServiceCollection, Action{ResultProblemDetailsOptions})"/>, with <typeparamref name="TTranslator"/> as the translator.</summary>
    public static IServiceCollection AddResultProblemDetails<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TTranslator>(
        this IServiceCollection services,
        Action<ResultProblemDetailsOptions>? configure = null)
        where TTranslator : class, IResultMessageTranslator
    {
        services.Replace(ServiceDescriptor.Singleton<IResultMessageTranslator, TTranslator>());
        return services.AddResultProblemDetails(configure);
    }

    /// <summary>
    /// Registers <typeparamref name="TEnricher"/> as an <see cref="IResultProblemDetailsEnricher"/> with
    /// <paramref name="lifetime"/> (scoped by default, so it can take scoped dependencies). Each enricher runs once
    /// per failure the package answers, in registration order; registering the same type again changes nothing.
    /// Safe in a trimmed or Native AOT app: the annotation keeps <typeparamref name="TEnricher"/>'s constructors.
    /// </summary>
    public static IServiceCollection AddResultProblemDetailsEnricher<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TEnricher>(
        this IServiceCollection services,
        ServiceLifetime lifetime = ServiceLifetime.Scoped)
        where TEnricher : class, IResultProblemDetailsEnricher
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddEnumerable(ServiceDescriptor.Describe(typeof(IResultProblemDetailsEnricher), typeof(TEnricher), lifetime));
        return services;
    }

    /// <summary>
    /// Registers <typeparamref name="TObserver"/> as an <see cref="IResultFailureObserver"/> with
    /// <paramref name="lifetime"/> (scoped by default, so it can take scoped dependencies such as a DbContext). Each
    /// observer runs once per failure the package answers, after the response is written, in registration order;
    /// registering the same type again changes nothing. Safe in a trimmed or Native AOT app: the annotation keeps
    /// <typeparamref name="TObserver"/>'s constructors.
    /// </summary>
    public static IServiceCollection AddResultFailureObserver<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TObserver>(
        this IServiceCollection services,
        ServiceLifetime lifetime = ServiceLifetime.Scoped)
        where TObserver : class, IResultFailureObserver
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddEnumerable(ServiceDescriptor.Describe(typeof(IResultFailureObserver), typeof(TObserver), lifetime));
        return services;
    }

    /// <summary>
    /// Registers every concrete <see cref="IValidator"/> in <paramref name="assemblies"/> (the calling
    /// assembly when none are given) and installs <see cref="ValidateModelFilter"/> as a global MVC
    /// filter, once. Validators are singletons: an <c>AbstractValidator&lt;T&gt;</c> is a rule set, not
    /// request state. In a trimmed or Native AOT app use <see cref="AddResultValidator{TValidator}"/>.
    /// </summary>
    [RequiresUnreferencedCode(ScanningMessage)]
    // GetCallingAssembly reads the caller's stack frame; inlining this method would make it report the caller's caller.
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static IServiceCollection AddResultValidation(this IServiceCollection services, params Assembly[] assemblies)
    {
        var scan = assemblies.Length == 0 ? [Assembly.GetCallingAssembly()] : assemblies;

        foreach (var type in scan.SelectMany(SafeTypes))
        {
            if (type.IsAbstract || type.IsInterface || type.IsGenericTypeDefinition) continue;
            if (!typeof(IValidator).IsAssignableFrom(type)) continue;

            services.TryAddEnumerable(ServiceDescriptor.Singleton(typeof(IValidator), type));
        }

        return services.AddValidateModelFilter();
    }

    /// <summary>
    /// Registers one validator and installs the filter, for callers that prefer no scanning. Safe in a trimmed
    /// or Native AOT app: the annotation keeps <typeparamref name="TValidator"/>'s constructors.
    /// </summary>
    public static IServiceCollection AddResultValidator<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TValidator>(this IServiceCollection services)
        where TValidator : class, IValidator
    {
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidator, TValidator>());
        return services.AddValidateModelFilter();
    }

    private static IServiceCollection AddValidateModelFilter(this IServiceCollection services)
    {
        services.TryAddSingleton<ValidateModelFilter>();
        services.Configure<MvcOptions>(options =>
        {
            var installed = options.Filters
                .OfType<ServiceFilterAttribute>()
                .Any(f => f.ServiceType == typeof(ValidateModelFilter));
            if (!installed)
                options.Filters.AddService<ValidateModelFilter>();
        });
        return services;
    }

    [RequiresUnreferencedCode(ScanningMessage)]
    private static IEnumerable<Type> SafeTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException e)
        {
            return e.Types.Where(t => t != null)!;
        }
    }
}
