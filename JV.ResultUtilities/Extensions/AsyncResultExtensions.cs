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
/// <remarks>
/// Both twins, on both receivers, run one shared async core per combinator. The core takes the caller's
/// delegate as an argument and a static lambda that invokes it with or without the token, so a call
/// allocates no closure and runs exactly one state machine.
/// </remarks>
public static class AsyncResultExtensions
{
    extension<TValue>(Task<Result<TValue>> resultTask)
    {
        public Task<Result<TResult>> MapAsync<TResult>(Func<TValue, Task<TResult>> mapper)
            => MapCoreAsync(ResultSource<TValue>.FromTask(resultTask), static (value, map, _) => map(value), mapper,
                CancellationToken.None);

        public Task<Result<TResult>> MapAsync<TResult>(
            Func<TValue, CancellationToken, Task<TResult>> mapper,
            CancellationToken cancellationToken)
            => MapCoreAsync(ResultSource<TValue>.FromTask(resultTask), static (value, map, ct) => map(value, ct), mapper,
                cancellationToken);

        public Task<Result<TResult>> BindAsync<TResult>(Func<TValue, Task<Result<TResult>>> binder)
            => BindCoreAsync(ResultSource<TValue>.FromTask(resultTask), static (value, bind, _) => bind(value), binder,
                CancellationToken.None);

        public Task<Result<TResult>> BindAsync<TResult>(
            Func<TValue, CancellationToken, Task<Result<TResult>>> binder,
            CancellationToken cancellationToken)
            => BindCoreAsync(ResultSource<TValue>.FromTask(resultTask), static (value, bind, ct) => bind(value, ct), binder,
                cancellationToken);

        /// <summary>
        /// Binds a Task&lt;Result&lt;TValue&gt;&gt; to a synchronous function that returns a Result.
        /// </summary>
        public async Task<Result<TResult>> BindSync<TResult>(Func<TValue, Result<TResult>> binder)
        {
            var result = await resultTask;
            return result.IsSuccessful
                ? binder(result.Value)
                : Result.Fail<TResult>(result);
        }

        /// <summary>
        /// Maps a Task&lt;Result&lt;TValue&gt;&gt; using a synchronous mapper function.
        /// </summary>
        public async Task<Result<TResult>> MapSync<TResult>(Func<TValue, TResult> mapper)
        {
            var result = await resultTask;
            return result.IsSuccessful
                ? Result.Ok(mapper(result.Value))
                : Result.Fail<TResult>(result);
        }

        public Task<TResult> MatchAsync<TResult>(
            Func<TValue, Task<TResult>> onSuccess,
            Func<IEnumerable<ValidationMessage.ValidationMessage>, Task<TResult>> onFailure)
            => MatchCoreAsync(ResultSource<TValue>.FromTask(resultTask),
                static (value, handlers, _) => handlers.OnSuccess(value),
                static (messages, handlers, _) => handlers.OnFailure(messages),
                (OnSuccess: onSuccess, OnFailure: onFailure),
                CancellationToken.None);

        public Task<TResult> MatchAsync<TResult>(
            Func<TValue, CancellationToken, Task<TResult>> onSuccess,
            Func<IEnumerable<ValidationMessage.ValidationMessage>, CancellationToken, Task<TResult>> onFailure,
            CancellationToken cancellationToken)
            => MatchCoreAsync(ResultSource<TValue>.FromTask(resultTask),
                static (value, handlers, ct) => handlers.OnSuccess(value, ct),
                static (messages, handlers, ct) => handlers.OnFailure(messages, ct),
                (OnSuccess: onSuccess, OnFailure: onFailure),
                cancellationToken);

        // Match async with sync handlers
        public async Task<TResult> MatchAsync<TResult>(
            Func<TValue, TResult> onSuccess,
            Func<IEnumerable<ValidationMessage.ValidationMessage>, TResult> onFailure)
        {
            var result = await resultTask;
            return result.IsSuccessful
                ? onSuccess(result.Value)
                : onFailure(result.ValidationMessages);
        }
    }

    extension<TValue>(Result<TValue> result)
    {
        /// <summary>
        /// Maps a Result to async operation returning Task&lt;Result&lt;TResult&gt;&gt;
        /// </summary>
        public Task<Result<TResult>> MapAsync<TResult>(Func<TValue, Task<TResult>> mapper)
            => MapCoreAsync(ResultSource<TValue>.FromResult(result), static (value, map, _) => map(value), mapper,
                CancellationToken.None);

        /// <summary>
        /// Maps a Result to an async operation that receives <paramref name="cancellationToken"/>.
        /// </summary>
        public Task<Result<TResult>> MapAsync<TResult>(
            Func<TValue, CancellationToken, Task<TResult>> mapper,
            CancellationToken cancellationToken)
            => MapCoreAsync(ResultSource<TValue>.FromResult(result), static (value, map, ct) => map(value, ct), mapper,
                cancellationToken);

        /// <summary>
        /// Binds a Result to async operation returning Task&lt;Result&lt;TResult&gt;&gt;
        /// </summary>
        public Task<Result<TResult>> BindAsync<TResult>(Func<TValue, Task<Result<TResult>>> binder)
            => BindCoreAsync(ResultSource<TValue>.FromResult(result), static (value, bind, _) => bind(value), binder,
                CancellationToken.None);

        /// <summary>
        /// Binds a Result to an async operation that receives <paramref name="cancellationToken"/>.
        /// </summary>
        public Task<Result<TResult>> BindAsync<TResult>(
            Func<TValue, CancellationToken, Task<Result<TResult>>> binder,
            CancellationToken cancellationToken)
            => BindCoreAsync(ResultSource<TValue>.FromResult(result), static (value, bind, ct) => bind(value, ct), binder,
                cancellationToken);

        // Match for Result<T> with async handlers
        public Task<TResult> MatchAsync<TResult>(
            Func<TValue, Task<TResult>> onSuccess,
            Func<IEnumerable<ValidationMessage.ValidationMessage>, Task<TResult>> onFailure)
            => MatchCoreAsync(ResultSource<TValue>.FromResult(result),
                static (value, handlers, _) => handlers.OnSuccess(value),
                static (messages, handlers, _) => handlers.OnFailure(messages),
                (OnSuccess: onSuccess, OnFailure: onFailure),
                CancellationToken.None);

        public Task<TResult> MatchAsync<TResult>(
            Func<TValue, CancellationToken, Task<TResult>> onSuccess,
            Func<IEnumerable<ValidationMessage.ValidationMessage>, CancellationToken, Task<TResult>> onFailure,
            CancellationToken cancellationToken)
            => MatchCoreAsync(ResultSource<TValue>.FromResult(result),
                static (value, handlers, ct) => handlers.OnSuccess(value, ct),
                static (messages, handlers, ct) => handlers.OnFailure(messages, ct),
                (OnSuccess: onSuccess, OnFailure: onFailure),
                cancellationToken);
    }

    // For non-generic Result
    // Kept as a classic extension method: compiled from an extension block, its static form
    // (AsyncResultExtensions.MatchAsync(...)) would carry a bogus 'notnull' constraint on TResult in metadata and warn
    // CS8714 for a nullable type argument (dotnet/roslyn#79896). The extension form is unaffected.
    public static Task<TResult> MatchAsync<TResult>(
        this Task<Result> resultTask,
        Func<Task<TResult>> onSuccess,
        Func<IEnumerable<ValidationMessage.ValidationMessage>, Task<TResult>> onFailure)
        => MatchCoreAsync(resultTask,
            static (handlers, _) => handlers.OnSuccess(),
            static (messages, handlers, _) => handlers.OnFailure(messages),
            (OnSuccess: onSuccess, OnFailure: onFailure),
            CancellationToken.None);

    public static Task<TResult> MatchAsync<TResult>(
        this Task<Result> resultTask,
        Func<CancellationToken, Task<TResult>> onSuccess,
        Func<IEnumerable<ValidationMessage.ValidationMessage>, CancellationToken, Task<TResult>> onFailure,
        CancellationToken cancellationToken)
        => MatchCoreAsync(resultTask,
            static (handlers, ct) => handlers.OnSuccess(ct),
            static (messages, handlers, ct) => handlers.OnFailure(messages, ct),
            (OnSuccess: onSuccess, OnFailure: onFailure),
            cancellationToken);

    private static async Task<Result<TResult>> MapCoreAsync<TValue, TResult, TMapper>(
        ResultSource<TValue> source,
        Func<TValue, TMapper, CancellationToken, Task<TResult>> invoke,
        TMapper mapper,
        CancellationToken cancellationToken)
    {
        var result = source.IsPending ? await source.Pending : source.Ready;
        if (result.IsFailure)
            return Result.Fail<TResult>(result);

        cancellationToken.ThrowIfCancellationRequested();
        var mappedValue = await invoke(result.Value, mapper, cancellationToken);
        return Result.Ok(mappedValue);
    }

    private static async Task<Result<TResult>> BindCoreAsync<TValue, TResult, TBinder>(
        ResultSource<TValue> source,
        Func<TValue, TBinder, CancellationToken, Task<Result<TResult>>> invoke,
        TBinder binder,
        CancellationToken cancellationToken)
    {
        var result = source.IsPending ? await source.Pending : source.Ready;
        if (result.IsFailure)
            return Result.Fail<TResult>(result);

        cancellationToken.ThrowIfCancellationRequested();
        return await invoke(result.Value, binder, cancellationToken);
    }

    private static async Task<TResult> MatchCoreAsync<TValue, TResult, THandlers>(
        ResultSource<TValue> source,
        Func<TValue, THandlers, CancellationToken, Task<TResult>> onSuccess,
        Func<IEnumerable<ValidationMessage.ValidationMessage>, THandlers, CancellationToken, Task<TResult>> onFailure,
        THandlers handlers,
        CancellationToken cancellationToken)
    {
        var result = source.IsPending ? await source.Pending : source.Ready;
        cancellationToken.ThrowIfCancellationRequested();
        if (result.IsFailure)
            return await onFailure(result.ValidationMessages, handlers, cancellationToken);

        return await onSuccess(result.Value, handlers, cancellationToken);
    }

    private static async Task<TResult> MatchCoreAsync<TResult, THandlers>(
        Task<Result> resultTask,
        Func<THandlers, CancellationToken, Task<TResult>> onSuccess,
        Func<IEnumerable<ValidationMessage.ValidationMessage>, THandlers, CancellationToken, Task<TResult>> onFailure,
        THandlers handlers,
        CancellationToken cancellationToken)
    {
        var result = await resultTask;
        cancellationToken.ThrowIfCancellationRequested();
        if (result.IsFailure)
            return await onFailure(result.ValidationMessages, handlers, cancellationToken);

        return await onSuccess(handlers, cancellationToken);
    }
}
