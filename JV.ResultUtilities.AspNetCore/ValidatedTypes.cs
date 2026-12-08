using System.Reflection;
using JV.ResultUtilities.Validation;
using Microsoft.Extensions.DependencyInjection;

namespace JV.ResultUtilities.AspNetCore;

/// <summary>
/// The set of types the registered validators validate, read once per <c>WithResultValidation()</c> call
/// when its first endpoint is built. The validators are resolved in a temporary scope only to read
/// <see cref="IValidator.ValidatedType"/>; requests take their own instances from the request scope.
/// </summary>
internal sealed class ValidatedTypes
{
    private readonly Lock _gate = new();
    private HashSet<Type>? _types;

    /// <summary>
    /// True when an argument bound to one of <paramref name="handler"/>'s parameters can have a validator:
    /// some validated type is assignable to the parameter's declared type.
    /// </summary>
    public bool AnyAcceptedBy(MethodInfo handler, IServiceProvider applicationServices)
    {
        var types = Load(applicationServices);
        return handler.GetParameters().Any(p => types.Any(p.ParameterType.IsAssignableFrom));
    }

    private HashSet<Type> Load(IServiceProvider applicationServices)
    {
        lock (_gate)
        {
            return _types ??= Read(applicationServices);
        }
    }

    private static HashSet<Type> Read(IServiceProvider applicationServices)
    {
        using var scope = applicationServices.CreateScope();
        return scope.ServiceProvider.GetServices<IValidator>().Select(v => v.ValidatedType).ToHashSet();
    }
}
