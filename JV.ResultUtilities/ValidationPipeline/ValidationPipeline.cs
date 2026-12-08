using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace JV.ResultUtilities.ValidationPipeline;

public class ValidationPipeline<T>
{
    private readonly List<Func<T, Result>> _syncValidators = new();
    private readonly List<Func<T, CancellationToken, Task<Result>>> _asyncValidators = new();

    /// <summary>
    /// When true, validation stops on the first failure instead of collecting all errors.
    /// </summary>
    public bool ShortCircuit { get; set; }

    public ValidationPipeline<T> AddRule(Func<T, Result> validator)
    {
        _syncValidators.Add(validator);
        return this;
    }

    public ValidationPipeline<T> AddRule(Func<T, Task<Result>> validator)
        => AddRule((value, _) => validator(value));

    /// <summary>
    /// Adds an asynchronous rule that receives the token passed to
    /// <see cref="ValidateAsync(T, CancellationToken)"/>.
    /// </summary>
    public ValidationPipeline<T> AddRule(Func<T, CancellationToken, Task<Result>> validator)
    {
        _asyncValidators.Add(validator);
        return this;
    }

    /// <summary>
    /// Runs the synchronous rules, then the asynchronous rules, with <see cref="CancellationToken.None"/>.
    /// </summary>
    public Task<Result<T>> ValidateAsync(T value) => ValidateAsync(value, CancellationToken.None);

    /// <summary>
    /// Runs the synchronous rules, then the asynchronous rules. The token reaches every asynchronous
    /// rule and is checked before each one starts (before the batch when <see cref="ShortCircuit"/> is
    /// false), so a cancelled token stops validation with <see cref="OperationCanceledException"/>.
    /// A rule cancelled mid-run usually surfaces as its subclass <see cref="TaskCanceledException"/>.
    /// </summary>
    public async Task<Result<T>> ValidateAsync(T value, CancellationToken cancellationToken)
    {
        var messages = CollectSyncMessages(value);
        if (ShortCircuit && messages.Count > 0)
            return Result.Error(messages);

        messages.AddRange(await CollectAsyncMessagesAsync(value, cancellationToken));
        return ToResult(value, messages);
    }

    /// <summary>
    /// Validates synchronously. Throws <see cref="InvalidOperationException"/> if async rules have been added.
    /// Use <see cref="ValidateAsync(T)"/> when async rules are present.
    /// </summary>
    public Result<T> Validate(T value)
    {
        if (_asyncValidators.Count != 0)
            throw new InvalidOperationException(
                "Cannot use synchronous Validate() when async rules are registered. Use ValidateAsync() instead.");

        return ToResult(value, CollectSyncMessages(value));
    }

    private List<ValidationMessage.ValidationMessage> CollectSyncMessages(T value)
    {
        var messages = new List<ValidationMessage.ValidationMessage>();
        foreach (var validator in _syncValidators)
        {
            var result = validator(value);
            messages.AddRange(result.ValidationMessages);
            if (ShortCircuit && result.IsFailure)
                return messages;
        }

        return messages;
    }

    private Task<IReadOnlyList<ValidationMessage.ValidationMessage>> CollectAsyncMessagesAsync(
        T value, CancellationToken cancellationToken)
    {
        if (_asyncValidators.Count == 0)
            return Task.FromResult<IReadOnlyList<ValidationMessage.ValidationMessage>>([]);

        if (ShortCircuit)
            return FirstAsyncFailureAsync(value, cancellationToken);

        return AllAsyncFailuresAsync(value, cancellationToken);
    }

    private async Task<IReadOnlyList<ValidationMessage.ValidationMessage>> FirstAsyncFailureAsync(
        T value, CancellationToken cancellationToken)
    {
        foreach (var validator in _asyncValidators)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = await validator(value, cancellationToken);
            if (result.IsFailure)
                return result.ValidationMessages;
        }

        return [];
    }

    private async Task<IReadOnlyList<ValidationMessage.ValidationMessage>> AllAsyncFailuresAsync(
        T value, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Each call runs inside its own async lambda, so a rule that throws synchronously faults its own
        // task instead of abandoning the rules that already started.
        var results = await Task.WhenAll(
            _asyncValidators.Select(async validator => await validator(value, cancellationToken)));
        return results.SelectMany(result => result.ValidationMessages).ToList();
    }

    private static Result<T> ToResult(T value, List<ValidationMessage.ValidationMessage> messages)
    {
        if (messages.Count > 0)
            return Result.Error(messages);

        return Result.Ok(value);
    }
}
