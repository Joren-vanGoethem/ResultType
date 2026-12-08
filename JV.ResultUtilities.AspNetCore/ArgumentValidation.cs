using JV.ResultUtilities.Validation;

namespace JV.ResultUtilities.AspNetCore;

/// <summary>
/// Runs the registered <see cref="IValidator"/> for each argument whose runtime type has one, in order,
/// and stops at the first failure. Shared by <see cref="ValidateModelFilter"/> (MVC) and
/// <see cref="ResultEndpointConventionBuilderExtensions.WithResultValidation{TBuilder}"/> (minimal APIs),
/// so both pick validators the same way.
/// </summary>
internal sealed class ArgumentValidation(IEnumerable<IValidator> validators)
{
    private readonly Dictionary<Type, IValidator> _validatorMap =
        validators.ToDictionary(v => v.ValidatedType);

    /// <summary>The first failed result, or <c>null</c> when every validated argument passes.</summary>
    public async Task<ResultType?> FindFailureAsync(IEnumerable<object?> arguments, CancellationToken cancellationToken)
    {
        foreach (var argument in arguments)
        {
            if (argument is null) continue;

            if (!_validatorMap.TryGetValue(argument.GetType(), out var validator))
                continue;

            var result = await validator.ValidateObjectAsync(argument, cancellationToken);

            if (result.IsFailure)
                return result;
        }

        return null;
    }
}
