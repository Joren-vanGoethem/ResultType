using System.Runtime.CompilerServices;

namespace ResultTests;

/// <summary>
/// Runs a parallel scenario where one delegate faults late and another throws synchronously, then
/// forces finalization and reports whether the late fault surfaced as an unobserved task exception —
/// which is what happens when the synchronous throw abandons the task that already started.
/// </summary>
internal static class UnobservedTaskProbe
{
    /// <summary>
    /// <paramref name="runParallel"/> receives the delegates' body as one function: item 1 faults after a
    /// gate opens, with a message carrying a unique marker; item 2 throws synchronously. Call it from
    /// non-async lambdas, so the synchronous throw reaches the code under test. Returns true when the
    /// marked fault was never observed.
    /// </summary>
    public static async Task<bool> LateFaultWasUnobservedAsync<TResult>(Func<Func<int, Task<TResult>>, Task> runParallel)
    {
        var marker = Guid.NewGuid().ToString();
        var unobserved = false;
        EventHandler<UnobservedTaskExceptionEventArgs> handler = (_, e) =>
        {
            if (e.Exception.Flatten().InnerExceptions.Any(inner => inner.Message == marker))
                unobserved = true;
        };

        TaskScheduler.UnobservedTaskException += handler;
        try
        {
            await RunOutOfLineAsync(runParallel, marker);
            for (var attempt = 0; attempt < 3 && !unobserved; attempt++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            return unobserved;
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= handler;
        }
    }

    /// <summary>Kept out of line so no local in the caller still points at the faulted task.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task RunOutOfLineAsync<TResult>(Func<Func<int, Task<TResult>>, Task> runParallel, string marker)
    {
        var gate = new TaskCompletionSource();
        var run = runParallel(item => item == 1 ? FaultAfterAsync<TResult>(gate.Task, marker) : ThrowNow<TResult>());
        gate.SetResult();

        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => run);
    }

    private static async Task<TResult> FaultAfterAsync<TResult>(Task gate, string marker)
    {
        await gate;
        throw new InvalidOperationException(marker);
    }

    private static Task<TResult> ThrowNow<TResult>() => throw new InvalidOperationException("synchronous");
}
