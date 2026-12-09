using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace JV.ResultUtilities;

/// <summary>
/// Starts one delegate per item and awaits them together: the parallel traversals and the validation
/// pipeline's parallel rules run their delegates this way. The batch ends exactly as it did when every item ran
/// in its own async lambda (<c>async item => await invoke(item)</c>), without paying for a state machine per
/// item when every item succeeds.
/// </summary>
internal static class ParallelBatch
{
    /// <summary>
    /// Calls <paramref name="invoke"/> for every item, in order, and returns a task that completes when every
    /// returned task has. <paramref name="arg"/> and <paramref name="cancellationToken"/> reach every call.
    /// </summary>
    public static Task<TResult[]> WhenAll<TItem, TArg, TResult>(
        IEnumerable<TItem> items,
        Func<TItem, TArg, CancellationToken, Task<TResult>> invoke,
        TArg arg,
        CancellationToken cancellationToken)
    {
        var tasks = new List<Task<TResult>>(items.TryGetNonEnumeratedCount(out var count) ? count : 0);
        foreach (var item in items)
            tasks.Add(Start(invoke, item, arg, cancellationToken));

        var all = Task.WhenAll(tasks);
        return all.IsCompletedSuccessfully ? all : SettleAsync(all, tasks);
    }

    /// <summary>
    /// Calls <paramref name="invoke"/> for one item without letting it throw. A delegate that throws before
    /// returning its task would otherwise abandon the tasks already started, leaving their faults unobserved;
    /// the exception becomes the item's task instead, and <see cref="SettleAsync{TResult}"/> gives that task the
    /// state the async lambda gave it. A null task faults with <see cref="NullReferenceException"/>, as awaiting
    /// it did.
    /// </summary>
    private static Task<TResult> Start<TItem, TArg, TResult>(
        Func<TItem, TArg, CancellationToken, Task<TResult>> invoke,
        TItem item,
        TArg arg,
        CancellationToken cancellationToken)
    {
        Task<TResult>? task;
        try
        {
            task = invoke(item, arg, cancellationToken);
        }
        catch (Exception exception)
        {
            return Task.FromException<TResult>(exception);
        }

        return task ?? AwaitAsync<TResult>(null);
    }

    /// <summary>
    /// Waits for a batch that has not succeeded yet. When it fails, awaits every unsuccessful item in its own
    /// async method, as the async lambda per item did, and ends the batch over those: an item faulted with
    /// <see cref="OperationCanceledException"/> then counts as canceled, an item keeps only its first exception,
    /// and a fault still wins over a cancellation. So the same exception surfaces, in the same task state.
    /// </summary>
    private static async Task<TResult[]> SettleAsync<TResult>(Task<TResult[]> all, List<Task<TResult>> tasks)
    {
        await ((Task)all).ConfigureAwait(
            ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
        if (all.IsCompletedSuccessfully)
            return all.Result;

        _ = all.Exception; // Observed here; the batch below reports the same failure.
        for (var i = 0; i < tasks.Count; i++)
        {
            if (!tasks[i].IsCompletedSuccessfully)
                tasks[i] = AwaitAsync(tasks[i]);
        }

        return await Task.WhenAll(tasks);
    }

    /// <summary>
    /// Awaits <paramref name="task"/> in an async method, which gives the returned task the state the async
    /// lambda gave it: awaiting a null task throws <see cref="NullReferenceException"/>, an async method that
    /// ends in <see cref="OperationCanceledException"/> is canceled rather than faulted, and a task with several
    /// exceptions rethrows only its first.
    /// </summary>
    private static async Task<TResult> AwaitAsync<TResult>(Task<TResult>? task) => await task!;
}
