using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace JV.ResultUtilities.Extensions;

/// <summary>
/// Traverse a collection with a Result-returning transform. Each async overload has a token-aware twin:
/// its transform receives the <see cref="CancellationToken"/> passed as the last argument, and it throws
/// <see cref="OperationCanceledException"/> before the next item (sequential) or before the batch
/// (parallel) once that token is cancelled.
/// </summary>
public static class ResultCollectionExtensions
{
    extension<T>(IEnumerable<T> source)
    {
        // Transform a collection where any failure fails the entire operation
        public Result<IEnumerable<TResult>> TraverseAll<TResult>(
            Func<T, Result<TResult>> transform)
            => Partition(source, transform).ToAllOrNothing();

        public Task<Result<IEnumerable<TResult>>> TraverseAllAsync<TResult>(
            Func<T, Task<Result<TResult>>> transform)
            => TraverseSequentiallyAsync(source, static (item, f, _) => f(item), transform,
                static partitioned => partitioned.ToAllOrNothing(), CancellationToken.None);

        public Task<Result<IEnumerable<TResult>>> TraverseAllAsync<TResult>(
            Func<T, CancellationToken, Task<Result<TResult>>> transform,
            CancellationToken cancellationToken)
            => TraverseSequentiallyAsync(source, static (item, f, ct) => f(item, ct), transform,
                static partitioned => partitioned.ToAllOrNothing(), cancellationToken);

        /// <summary>
        /// Runs all transforms in parallel and collects all errors.
        /// </summary>
        public Task<Result<IEnumerable<TResult>>> TraverseAllParallelAsync<TResult>(
            Func<T, Task<Result<TResult>>> transform)
            => TraverseInParallelAsync(source, static (item, f, _) => f(item), transform,
                static partitioned => partitioned.ToAllOrNothing(), CancellationToken.None);

        /// <summary>
        /// Runs all transforms in parallel, each receiving <paramref name="cancellationToken"/>, and collects all errors.
        /// </summary>
        public Task<Result<IEnumerable<TResult>>> TraverseAllParallelAsync<TResult>(
            Func<T, CancellationToken, Task<Result<TResult>>> transform,
            CancellationToken cancellationToken)
            => TraverseInParallelAsync(source, static (item, f, ct) => f(item, ct), transform,
                static partitioned => partitioned.ToAllOrNothing(), cancellationToken);

        /// <summary>
        /// Transforms items, returning successful values and collecting validation errors from failures.
        /// </summary>
        public (Result<IEnumerable<TResult>> Results, IEnumerable<ValidationMessage.ValidationMessage> Errors) TraversePartialWithErrors<TResult>(
            Func<T, Result<TResult>> transform)
            => Partition(source, transform).ToPartial();

        /// <summary>
        /// Transforms items asynchronously, returning successful values and collecting validation errors from failures.
        /// </summary>
        public Task<(Result<IEnumerable<TResult>> Results, IEnumerable<ValidationMessage.ValidationMessage> Errors)> TraversePartialWithErrorsAsync<TResult>(
            Func<T, Task<Result<TResult>>> transform)
            => TraverseSequentiallyAsync(source, static (item, f, _) => f(item), transform,
                static partitioned => partitioned.ToPartial(), CancellationToken.None);

        /// <summary>
        /// Transforms items asynchronously, each receiving <paramref name="cancellationToken"/>, returning
        /// successful values and collecting validation errors from failures.
        /// </summary>
        public Task<(Result<IEnumerable<TResult>> Results, IEnumerable<ValidationMessage.ValidationMessage> Errors)> TraversePartialWithErrorsAsync<TResult>(
            Func<T, CancellationToken, Task<Result<TResult>>> transform,
            CancellationToken cancellationToken)
            => TraverseSequentiallyAsync(source, static (item, f, ct) => f(item, ct), transform,
                static partitioned => partitioned.ToPartial(), cancellationToken);

        /// <summary>
        /// Transforms items asynchronously in parallel, returning successful values and collecting validation errors from failures.
        /// </summary>
        public Task<(Result<IEnumerable<TResult>> Results, IEnumerable<ValidationMessage.ValidationMessage> Errors)> TraversePartialWithErrorsParallelAsync<TResult>(
            Func<T, Task<Result<TResult>>> transform)
            => TraverseInParallelAsync(source, static (item, f, _) => f(item), transform,
                static partitioned => partitioned.ToPartial(), CancellationToken.None);

        /// <summary>
        /// Transforms items asynchronously in parallel, each receiving <paramref name="cancellationToken"/>,
        /// returning successful values and collecting validation errors from failures.
        /// </summary>
        public Task<(Result<IEnumerable<TResult>> Results, IEnumerable<ValidationMessage.ValidationMessage> Errors)> TraversePartialWithErrorsParallelAsync<TResult>(
            Func<T, CancellationToken, Task<Result<TResult>>> transform,
            CancellationToken cancellationToken)
            => TraverseInParallelAsync(source, static (item, f, ct) => f(item, ct), transform,
                static partitioned => partitioned.ToPartial(), cancellationToken);
    }

    /// <summary>
    /// The one implementation of the sequential async traversals: awaits <paramref name="invoke"/> item by item,
    /// checking the token before each, and hands the partitioned results to <paramref name="finish"/>.
    /// <paramref name="invoke"/> calls the caller's <paramref name="transform"/> with or without the token, so
    /// no overload allocates a closure or runs a second state machine.
    /// </summary>
    private static async Task<TOut> TraverseSequentiallyAsync<T, TResult, TTransform, TOut>(
        IEnumerable<T> source,
        Func<T, TTransform, CancellationToken, Task<Result<TResult>>> invoke,
        TTransform transform,
        Func<Partitioned<TResult>, TOut> finish,
        CancellationToken cancellationToken)
    {
        var partitioned = new Partitioned<TResult>();
        foreach (var item in source)
        {
            cancellationToken.ThrowIfCancellationRequested();
            partitioned.Add(await invoke(item, transform, cancellationToken));
        }

        return finish(partitioned);
    }

    /// <summary>
    /// The one implementation of the parallel traversals: starts <paramref name="invoke"/> for every item once
    /// the token is checked, awaits them together and hands the partitioned results to <paramref name="finish"/>.
    /// A null source or transform faults the returned task with <see cref="ArgumentNullException"/>.
    /// </summary>
    private static async Task<TOut> TraverseInParallelAsync<T, TResult, TTransform, TOut>(
        IEnumerable<T> source,
        Func<T, TTransform, CancellationToken, Task<Result<TResult>>> invoke,
        TTransform transform,
        Func<Partitioned<TResult>, TOut> finish,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(transform);
        cancellationToken.ThrowIfCancellationRequested();
        var results = await ParallelBatch.WhenAll(source, invoke, transform, cancellationToken);
        return finish(Partition(results));
    }

    private static Partitioned<TResult> Partition<TResult>(IEnumerable<Result<TResult>> results)
        => Partition(results, static result => result);

    /// <summary>
    /// Applies <paramref name="transform"/> item by item. Like the loops it replaced, a null source throws
    /// <see cref="NullReferenceException"/> and a null transform is only touched when there is an item.
    /// </summary>
    private static Partitioned<TResult> Partition<T, TResult>(IEnumerable<T> source, Func<T, Result<TResult>> transform)
    {
        var partitioned = new Partitioned<TResult>();
        foreach (var item in source)
            partitioned.Add(transform(item));

        return partitioned;
    }

    /// <summary>
    /// The successful values and the failure messages of a traversal, in input order.
    /// </summary>
    private readonly struct Partitioned<TResult>
    {
        private readonly List<TResult> _values = [];
        private readonly List<ValidationMessage.ValidationMessage> _errors = [];

        public Partitioned()
        {
        }

        public void Add(Result<TResult> result)
        {
            if (result.IsFailure)
            {
                _errors.AddRange(result.ValidationMessages);
                return;
            }

            _values.Add(result.Value);
        }

        public Result<IEnumerable<TResult>> ToAllOrNothing()
        {
            if (_errors.Count > 0)
                return Result.Create<IEnumerable<TResult>>(default!, _errors);

            return Result.Ok<IEnumerable<TResult>>(_values);
        }

        public (Result<IEnumerable<TResult>> Results, IEnumerable<ValidationMessage.ValidationMessage> Errors) ToPartial()
            => (Result.Ok<IEnumerable<TResult>>(_values), _errors);
    }
}
