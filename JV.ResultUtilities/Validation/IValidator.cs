using System;
using System.Threading;
using System.Threading.Tasks;

namespace JV.ResultUtilities.Validation;

/// <summary>
/// Non-generic validator interface for discovering and invoking validators without reflection.
/// </summary>
public interface IValidator
{
    Type ValidatedType { get; }
    ResultType ValidateObject(object instance);

    /// <summary>
    /// Validates <paramref name="instance"/> with <see cref="CancellationToken.None"/>.
    /// </summary>
    Task<ResultType> ValidateObjectAsync(object instance) => ValidateObjectAsync(instance, CancellationToken.None);

    /// <summary>
    /// Validates <paramref name="instance"/>. Implementations pass <paramref name="cancellationToken"/>
    /// to their asynchronous rules and may throw <see cref="OperationCanceledException"/> when it is cancelled.
    /// </summary>
    Task<ResultType> ValidateObjectAsync(object instance, CancellationToken cancellationToken);
}
