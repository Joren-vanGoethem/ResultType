using System;
using System.Collections.Generic;
using System.Linq;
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
    // Transform a collection where any failure fails the entire operation
    public static Result<IEnumerable<TResult>> TraverseAll<T, TResult>(
        this IEnumerable<T> source,
        Func<T, Result<TResult>> transform)
        => Partition(source, transform).ToAllOrNothing();

    public static Task<Result<IEnumerable<TResult>>> TraverseAllAsync<T, TResult>(
        this IEnumerable<T> source,
        Func<T, Task<Result<TResult>>> transform)
        => source.TraverseAllAsync((item, _) => transform(item), CancellationToken.None);

    public static async Task<Result<IEnumerable<TResult>>> TraverseAllAsync<T, TResult>(
        this IEnumerable<T> source,
        Func<T, CancellationToken, Task<Result<TResult>>> transform,
        CancellationToken cancellationToken)
        => Partition(await RunSequentiallyAsync(source, transform, cancellationToken)).ToAllOrNothing();

    /// <summary>
    /// Runs all transforms in parallel and collects all errors.
    /// </summary>
    public static async Task<Result<IEnumerable<TResult>>> TraverseAllParallelAsync<T, TResult>(
        this IEnumerable<T> source,
        Func<T, Task<Result<TResult>>> transform)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(transform);
        return await source.TraverseAllParallelAsync((item, _) => transform(item), CancellationToken.None);
    }

    /// <summary>
    /// Runs all transforms in parallel, each receiving <paramref name="cancellationToken"/>, and collects all errors.
    /// </summary>
    public static async Task<Result<IEnumerable<TResult>>> TraverseAllParallelAsync<T, TResult>(
        this IEnumerable<T> source,
        Func<T, CancellationToken, Task<Result<TResult>>> transform,
        CancellationToken cancellationToken)
        => Partition(await RunInParallelAsync(source, transform, cancellationToken)).ToAllOrNothing();

    /// <summary>
    /// Transforms items, returning successful values and collecting validation errors from failures.
    /// </summary>
    public static (Result<IEnumerable<TResult>> Results, IEnumerable<ValidationMessage.ValidationMessage> Errors) TraversePartialWithErrors<T, TResult>(
        this IEnumerable<T> source,
        Func<T, Result<TResult>> transform)
        => Partition(source, transform).ToPartial();

    /// <summary>
    /// Transforms items asynchronously, returning successful values and collecting validation errors from failures.
    /// </summary>
    public static Task<(Result<IEnumerable<TResult>> Results, IEnumerable<ValidationMessage.ValidationMessage> Errors)> TraversePartialWithErrorsAsync<T, TResult>(
        this IEnumerable<T> source,
        Func<T, Task<Result<TResult>>> transform)
        => source.TraversePartialWithErrorsAsync((item, _) => transform(item), CancellationToken.None);

    /// <summary>
    /// Transforms items asynchronously, each receiving <paramref name="cancellationToken"/>, returning
    /// successful values and collecting validation errors from failures.
    /// </summary>
    public static async Task<(Result<IEnumerable<TResult>> Results, IEnumerable<ValidationMessage.ValidationMessage> Errors)> TraversePartialWithErrorsAsync<T, TResult>(
        this IEnumerable<T> source,
        Func<T, CancellationToken, Task<Result<TResult>>> transform,
        CancellationToken cancellationToken)
        => Partition(await RunSequentiallyAsync(source, transform, cancellationToken)).ToPartial();

    /// <summary>
    /// Transforms items asynchronously in parallel, returning successful values and collecting validation errors from failures.
    /// </summary>
    public static async Task<(Result<IEnumerable<TResult>> Results, IEnumerable<ValidationMessage.ValidationMessage> Errors)> TraversePartialWithErrorsParallelAsync<T, TResult>(
        this IEnumerable<T> source,
        Func<T, Task<Result<TResult>>> transform)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(transform);
        return await source.TraversePartialWithErrorsParallelAsync((item, _) => transform(item), CancellationToken.None);
    }

    /// <summary>
    /// Transforms items asynchronously in parallel, each receiving <paramref name="cancellationToken"/>,
    /// returning successful values and collecting validation errors from failures.
    /// </summary>
    public static async Task<(Result<IEnumerable<TResult>> Results, IEnumerable<ValidationMessage.ValidationMessage> Errors)> TraversePartialWithErrorsParallelAsync<T, TResult>(
        this IEnumerable<T> source,
        Func<T, CancellationToken, Task<Result<TResult>>> transform,
        CancellationToken cancellationToken)
        => Partition(await RunInParallelAsync(source, transform, cancellationToken)).ToPartial();

    private static async Task<List<Result<TResult>>> RunSequentiallyAsync<T, TResult>(
        IEnumerable<T> source,
        Func<T, CancellationToken, Task<Result<TResult>>> transform,
        CancellationToken cancellationToken)
    {
        var results = new List<Result<TResult>>();
        foreach (var item in source)
        {
            cancellationToken.ThrowIfCancellationRequested();
            results.Add(await transform(item, cancellationToken));
        }

        return results;
    }

    private static Task<Result<TResult>[]> RunInParallelAsync<T, TResult>(
        IEnumerable<T> source,
        Func<T, CancellationToken, Task<Result<TResult>>> transform,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(transform);
        cancellationToken.ThrowIfCancellationRequested();
        // Each call runs inside its own async lambda, so a transform that throws synchronously faults its
        // own task instead of abandoning the transforms that already started.
        return Task.WhenAll(source.Select(async item => await transform(item, cancellationToken)));
    }

    private static Partitioned<TResult> Partition<TResult>(IEnumerable<Result<TResult>> results)
        => Partition(results, result => result);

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
