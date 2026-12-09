using JV.ResultUtilities;
using JV.ResultUtilities.Extensions;
using JV.ResultUtilities.ValidationPipeline;

namespace ResultTests;

/// <summary>
/// Pins how a parallel batch ends when its delegates' tasks fail. Each item used to run in its own async
/// lambda, which turned a task faulted with <see cref="OperationCanceledException"/> into a canceled one, so a
/// real failure elsewhere in the batch still won. A batch that awaited the delegates' tasks directly reported
/// that cancellation instead of the failure. Covers the parallel traversals and the validation pipeline's
/// parallel rules, with tasks that have already ended and tasks that end after the batch started.
/// </summary>
public class ParallelBatchOutcomeTests
{
    public enum Outcome
    {
        /// <summary>Faulted with an <see cref="OperationCanceledException"/>, like <c>Task.Run(() => ct.ThrowIfCancellationRequested())</c>.</summary>
        FaultedWithCancellation,
        FaultedWithFailure,
        Canceled,
        Succeeded,
    }

    private const string TraverseAll = nameof(ResultCollectionExtensions.TraverseAllParallelAsync);
    private const string TraversePartial = nameof(ResultCollectionExtensions.TraversePartialWithErrorsParallelAsync);
    private const string Pipeline = "ValidationPipeline.ValidateAsync";

    public static TheoryData<string, bool> Batches => new()
    {
        { TraverseAll, false },
        { TraverseAll, true },
        { TraversePartial, false },
        { TraversePartial, true },
        { Pipeline, false },
        { Pipeline, true },
    };

    [Theory]
    [MemberData(nameof(Batches))]
    public async Task FaultedWithCancellation_AndAFailure_FaultsWithTheFailure(string batch, bool pending)
    {
        var errors = Errors(new OperationCanceledException("cancelled"), new InvalidOperationException("db down"));

        var run = RunBatch(batch, [Outcome.FaultedWithCancellation, Outcome.FaultedWithFailure], errors, pending);

        var thrown = await Assert.ThrowsAnyAsync<Exception>(() => run);
        Assert.Same(errors[1], thrown);
        Assert.Equal(TaskStatus.Faulted, run.Status);
    }

    [Theory]
    [MemberData(nameof(Batches))]
    public async Task FaultedWithCancellation_AndCanceled_IsCanceledWithTheFirstCancellation(string batch, bool pending)
    {
        var errors = Errors(new OperationCanceledException("cancelled"), null);

        var run = RunBatch(batch, [Outcome.FaultedWithCancellation, Outcome.Canceled], errors, pending);

        var thrown = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.Same(errors[0], thrown);
        Assert.Equal(TaskStatus.Canceled, run.Status);
    }

    [Theory]
    [MemberData(nameof(Batches))]
    public async Task FaultedWithCancellation_Alone_IsCanceled(string batch, bool pending)
    {
        var errors = Errors(new OperationCanceledException("cancelled"), null);

        var run = RunBatch(batch, [Outcome.FaultedWithCancellation, Outcome.Succeeded], errors, pending);

        var thrown = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.Same(errors[0], thrown);
        Assert.Equal(TaskStatus.Canceled, run.Status);
    }

    [Theory]
    [MemberData(nameof(Batches))]
    public async Task AllSucceeded_Succeeds(string batch, bool pending)
    {
        var run = RunBatch(batch, [Outcome.Succeeded, Outcome.Succeeded], Errors(null, null), pending);

        await run;
        Assert.Equal(TaskStatus.RanToCompletion, run.Status);
    }

    /// <summary>
    /// The shape from the review: a transform offloads work with <c>Task.Run</c> without handing it the token,
    /// so its cancellation faults the task, while another item fails for real.
    /// </summary>
    [Fact]
    public async Task TaskRunWithoutToken_CancelledWhileAnotherItemFails_ReportsTheFailure()
    {
        using var cts = new CancellationTokenSource();
        var cancelled = new TaskCompletionSource();

        var traversal = new[] { 0, 1 }.TraverseAllParallelAsync((item, ct) => Task.Run(() =>
        {
            if (item == 1)
            {
                cancelled.Task.Wait();
                throw new InvalidOperationException("db down");
            }

            cts.Cancel();
            cancelled.SetResult();
            ct.ThrowIfCancellationRequested();
            return Result.Ok(item);
        }), cts.Token);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => traversal);
        Assert.Equal("db down", thrown.Message);
        Assert.Equal(TaskStatus.Faulted, traversal.Status);
    }

    private static Exception?[] Errors(Exception? first, Exception? second) => [first, second];

    /// <summary>
    /// Runs <paramref name="batch"/> over one item per outcome. With <paramref name="pending"/>, every item's
    /// task ends only after the batch has started all of them.
    /// </summary>
    private static Task RunBatch(string batch, Outcome[] outcomes, Exception?[] errors, bool pending)
    {
        switch (batch)
        {
            case TraverseAll:
            {
                var items = new Items<Result<int>>(outcomes, errors, Result.Ok(1), pending);
                return items.End(Enumerable.Range(0, outcomes.Length).TraverseAllParallelAsync(items.Task));
            }
            case TraversePartial:
            {
                var items = new Items<Result<int>>(outcomes, errors, Result.Ok(1), pending);
                return items.End(Enumerable.Range(0, outcomes.Length).TraversePartialWithErrorsParallelAsync(items.Task));
            }
            case Pipeline:
            {
                var items = new Items<Result>(outcomes, errors, Result.Ok(), pending);
                var pipeline = new ValidationPipeline<int>();
                for (var i = 0; i < outcomes.Length; i++)
                {
                    var index = i;
                    pipeline.AddRule((_, _) => items.Task(index));
                }

                return items.End(pipeline.ValidateAsync(0, CancellationToken.None));
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(batch), batch, "Unknown batch.");
        }
    }

    /// <summary>
    /// One task per item. Each ends with its outcome when the batch asks for it, or, when pending, only once
    /// <see cref="End"/> runs after the batch has started every item.
    /// </summary>
    private sealed class Items<T>(Outcome[] outcomes, Exception?[] errors, T value, bool pending)
    {
        private readonly TaskCompletionSource<T>[] _sources =
            outcomes.Select(_ => new TaskCompletionSource<T>()).ToArray();

        public Task<T> Task(int index)
        {
            if (!pending)
                Complete(index);

            return _sources[index].Task;
        }

        public Task End(Task run)
        {
            if (pending)
            {
                for (var i = 0; i < _sources.Length; i++)
                    Complete(i);
            }

            return run;
        }

        private void Complete(int index)
        {
            var source = _sources[index];
            switch (outcomes[index])
            {
                case Outcome.FaultedWithCancellation:
                case Outcome.FaultedWithFailure:
                    source.SetException(errors[index]!);
                    break;
                case Outcome.Canceled:
                    source.SetCanceled();
                    break;
                case Outcome.Succeeded:
                    source.SetResult(value);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(index), outcomes[index], "Unknown outcome.");
            }
        }
    }
}
