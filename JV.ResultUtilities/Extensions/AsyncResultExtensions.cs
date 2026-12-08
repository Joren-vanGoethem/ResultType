using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace JV.ResultUtilities.Extensions;

/// <summary>
/// Async Map, Bind and Match. Each overload that takes an async delegate has a token-aware twin: its
/// delegate receives the <see cref="CancellationToken"/> passed as the last argument, and it throws
/// <see cref="OperationCanceledException"/> instead of invoking the delegate once that token is cancelled.
/// </summary>
public static class AsyncResultExtensions
{
    public static Task<Result<TResult>> MapAsync<TValue, TResult>(
        this Task<Result<TValue>> resultTask,
        Func<TValue, Task<TResult>> mapper)
        => resultTask.MapAsync((value, _) => mapper(value), CancellationToken.None);

    public static async Task<Result<TResult>> MapAsync<TValue, TResult>(
        this Task<Result<TValue>> resultTask,
        Func<TValue, CancellationToken, Task<TResult>> mapper,
        CancellationToken cancellationToken)
        => await (await resultTask).MapAsync(mapper, cancellationToken);

    public static Task<Result<TResult>> BindAsync<TValue, TResult>(
        this Task<Result<TValue>> resultTask,
        Func<TValue, Task<Result<TResult>>> binder)
        => resultTask.BindAsync((value, _) => binder(value), CancellationToken.None);

    public static async Task<Result<TResult>> BindAsync<TValue, TResult>(
        this Task<Result<TValue>> resultTask,
        Func<TValue, CancellationToken, Task<Result<TResult>>> binder,
        CancellationToken cancellationToken)
        => await (await resultTask).BindAsync(binder, cancellationToken);

    /// <summary>
    /// Maps a Result to async operation returning Task&lt;Result&lt;TResult&gt;&gt;
    /// </summary>
    public static Task<Result<TResult>> MapAsync<TValue, TResult>(
        this Result<TValue> result,
        Func<TValue, Task<TResult>> mapper)
        => result.MapAsync((value, _) => mapper(value), CancellationToken.None);

    /// <summary>
    /// Maps a Result to an async operation that receives <paramref name="cancellationToken"/>.
    /// </summary>
    public static async Task<Result<TResult>> MapAsync<TValue, TResult>(
        this Result<TValue> result,
        Func<TValue, CancellationToken, Task<TResult>> mapper,
        CancellationToken cancellationToken)
    {
        if (result.IsFailure)
            return Result.Fail<TResult>(result);

        cancellationToken.ThrowIfCancellationRequested();
        var mappedValue = await mapper(result.Value, cancellationToken);
        return Result.Ok(mappedValue);
    }

    /// <summary>
    /// Binds a Result to async operation returning Task&lt;Result&lt;TResult&gt;&gt;
    /// </summary>
    public static Task<Result<TResult>> BindAsync<TValue, TResult>(
        this Result<TValue> result,
        Func<TValue, Task<Result<TResult>>> binder)
        => result.BindAsync((value, _) => binder(value), CancellationToken.None);

    /// <summary>
    /// Binds a Result to an async operation that receives <paramref name="cancellationToken"/>.
    /// </summary>
    public static async Task<Result<TResult>> BindAsync<TValue, TResult>(
        this Result<TValue> result,
        Func<TValue, CancellationToken, Task<Result<TResult>>> binder,
        CancellationToken cancellationToken)
    {
        if (result.IsFailure)
            return Result.Fail<TResult>(result);

        cancellationToken.ThrowIfCancellationRequested();
        return await binder(result.Value, cancellationToken);
    }

    /// <summary>
    /// Binds a Task&lt;Result&lt;TValue&gt;&gt; to a synchronous function that returns a Result.
    /// </summary>
    public static async Task<Result<TResult>> BindSync<TValue, TResult>(
        this Task<Result<TValue>> resultTask,
        Func<TValue, Result<TResult>> binder)
    {
        var result = await resultTask;
        return result.IsSuccessful
            ? binder(result.Value)
            : Result.Fail<TResult>(result);
    }

    /// <summary>
    /// Maps a Task&lt;Result&lt;TValue&gt;&gt; using a synchronous mapper function.
    /// </summary>
    public static async Task<Result<TResult>> MapSync<TValue, TResult>(
        this Task<Result<TValue>> resultTask,
        Func<TValue, TResult> mapper)
    {
        var result = await resultTask;
        return result.IsSuccessful
            ? Result.Ok(mapper(result.Value))
            : Result.Fail<TResult>(result);
    }

    public static Task<TResult> MatchAsync<TValue, TResult>(
        this Task<Result<TValue>> resultTask,
        Func<TValue, Task<TResult>> onSuccess,
        Func<IEnumerable<ValidationMessage.ValidationMessage>, Task<TResult>> onFailure)
        => resultTask.MatchAsync(
            (value, _) => onSuccess(value),
            (messages, _) => onFailure(messages),
            CancellationToken.None);

    public static async Task<TResult> MatchAsync<TValue, TResult>(
        this Task<Result<TValue>> resultTask,
        Func<TValue, CancellationToken, Task<TResult>> onSuccess,
        Func<IEnumerable<ValidationMessage.ValidationMessage>, CancellationToken, Task<TResult>> onFailure,
        CancellationToken cancellationToken)
        => await (await resultTask).MatchAsync(onSuccess, onFailure, cancellationToken);

    // Match async with sync handlers
    public static async Task<TResult> MatchAsync<TValue, TResult>(
        this Task<Result<TValue>> resultTask,
        Func<TValue, TResult> onSuccess,
        Func<IEnumerable<ValidationMessage.ValidationMessage>, TResult> onFailure)
    {
        var result = await resultTask;
        return result.IsSuccessful
            ? onSuccess(result.Value)
            : onFailure(result.ValidationMessages);
    }

    // Match for Result<T> with async handlers
    public static Task<TResult> MatchAsync<TValue, TResult>(
        this Result<TValue> result,
        Func<TValue, Task<TResult>> onSuccess,
        Func<IEnumerable<ValidationMessage.ValidationMessage>, Task<TResult>> onFailure)
        => result.MatchAsync(
            (value, _) => onSuccess(value),
            (messages, _) => onFailure(messages),
            CancellationToken.None);

    public static async Task<TResult> MatchAsync<TValue, TResult>(
        this Result<TValue> result,
        Func<TValue, CancellationToken, Task<TResult>> onSuccess,
        Func<IEnumerable<ValidationMessage.ValidationMessage>, CancellationToken, Task<TResult>> onFailure,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (result.IsFailure)
            return await onFailure(result.ValidationMessages, cancellationToken);

        return await onSuccess(result.Value, cancellationToken);
    }

    // For non-generic Result
    public static Task<TResult> MatchAsync<TResult>(
        this Task<Result> resultTask,
        Func<Task<TResult>> onSuccess,
        Func<IEnumerable<ValidationMessage.ValidationMessage>, Task<TResult>> onFailure)
        => resultTask.MatchAsync(
            _ => onSuccess(),
            (messages, _) => onFailure(messages),
            CancellationToken.None);

    public static async Task<TResult> MatchAsync<TResult>(
        this Task<Result> resultTask,
        Func<CancellationToken, Task<TResult>> onSuccess,
        Func<IEnumerable<ValidationMessage.ValidationMessage>, CancellationToken, Task<TResult>> onFailure,
        CancellationToken cancellationToken)
    {
        var result = await resultTask;
        cancellationToken.ThrowIfCancellationRequested();
        if (result.IsFailure)
            return await onFailure(result.ValidationMessages, cancellationToken);

        return await onSuccess(cancellationToken);
    }
}
