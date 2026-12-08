using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace JV.ResultUtilities;

/// <summary>
/// Starts one delegate per item and awaits them together: the parallel traversals and the validation
/// pipeline's parallel rules run their delegates this way.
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

        return Task.WhenAll(tasks);
    }

    /// <summary>
    /// Calls <paramref name="invoke"/> for one item without letting it throw. A delegate that throws before
    /// returning its task would otherwise abandon the tasks already started, leaving their faults unobserved.
    /// Like the async lambda each item used to run in, the exception becomes the item's task instead: canceled
    /// for <see cref="OperationCanceledException"/>, faulted otherwise; a null task faults with
    /// <see cref="NullReferenceException"/>. Only those paths pay for a state machine.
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
            return AwaitAsync(Task.FromException<TResult>(exception));
        }

        return task ?? AwaitAsync<TResult>(null);
    }

    /// <summary>
    /// Awaits <paramref name="task"/> in an async method, which gives the returned task the state the async
    /// lambda gave it: awaiting a null task throws <see cref="NullReferenceException"/>, and an async method that
    /// ends in <see cref="OperationCanceledException"/> is canceled rather than faulted.
    /// </summary>
    private static async Task<TResult> AwaitAsync<TResult>(Task<TResult>? task) => await task!;
}
