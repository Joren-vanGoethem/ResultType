using JV.ResultUtilities;
using JV.ResultUtilities.Extensions;
using JV.ResultUtilities.ValidationMessage;

namespace ResultTests;

/// <summary>
/// MergeResults must stay linear: a fold that rebuilt the result at every step copied all messages
/// gathered so far, so 10,000 failures cost ~50 million copied references (~400 MB). The allocation
/// budgets below sit far under that and far over what one pass needs.
/// </summary>
public class MergeResultsScalingTests
{
    private const int Count = 10_000;
    private const long AllocationBudget = 16 * 1024 * 1024;

    private static readonly ValidationKeyDefinition Key = ValidationKeyDefinition.Create("item.invalid").WithIntParameter("index");

    private static readonly ValidationMessage[] Messages =
        Enumerable.Range(0, Count).Select(i => ValidationMessage.Create(Key, i)).ToArray();

    private static long Allocated(Action action)
    {
        action(); // warm up JIT so the measurement covers the merge only
        var before = GC.GetAllocatedBytesForCurrentThread();
        action();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    private static void AssertInOrder(IReadOnlyList<ValidationMessage> merged)
    {
        Assert.Equal(Count, merged.Count);
        for (var i = 0; i < Count; i++)
            Assert.Same(Messages[i], merged[i]);
    }

    [Fact]
    public void NonGeneric_ManyFailures_KeepsOrderAndAllocatesLinearly()
    {
        var results = Messages.Select(Result.Error).ToArray();

        AssertInOrder(results.MergeResults().ValidationMessages);
        Assert.InRange(Allocated(() => results.MergeResults()), 0, AllocationBudget);
    }

    [Fact]
    public void Generic_ManyFailures_KeepsOrderAndAllocatesLinearly()
    {
        var results = Messages.Select(m => (Result<int>)m).ToArray();

        var merged = results.MergeResults();

        Assert.True(merged.IsFailure);
        AssertInOrder(merged.ValidationMessages);
        Assert.InRange(Allocated(() => results.MergeResults()), 0, AllocationBudget);
    }

    [Fact]
    public void Generic_ManySuccesses_KeepsValueOrderAndAllocatesLinearly()
    {
        var results = Enumerable.Range(0, Count).Select(Result.Ok).ToArray();

        var merged = results.MergeResults();

        Assert.True(merged.IsSuccessful);
        Assert.Equal(Enumerable.Range(0, Count), merged.Value);
        Assert.InRange(Allocated(() => results.MergeResults()), 0, AllocationBudget);
    }

    [Fact]
    public void Generic_MixedResults_FailsWithOnlyTheFailuresMessagesInOrder()
    {
        Result<int>[] results = [Result.Ok(1), Messages[0], Result.Ok(2), Messages[1]];

        var merged = results.MergeResults();

        Assert.True(merged.IsFailure);
        Assert.Equal([Messages[0], Messages[1]], merged.ValidationMessages);
    }

    [Fact]
    public async Task AsyncNonGeneric_ManyFailures_KeepsOrder()
    {
        var tasks = Messages.Select(m => Task.FromResult(Result.Error(m)));

        AssertInOrder((await tasks.MergeResults()).ValidationMessages);
    }

    // Completed tasks make the async overloads run synchronously on this thread, so the per-thread
    // allocation counter measures the whole merge.
    [Fact]
    public void AsyncNonGeneric_CompletedTasks_AllocatesLinearly()
    {
        var tasks = Messages.Select(m => Task.FromResult(Result.Error(m))).ToArray();

        Assert.InRange(Allocated(() => tasks.MergeResults().GetAwaiter().GetResult()), 0, AllocationBudget);
    }

    [Fact]
    public void AsyncGeneric_CompletedTasks_AllocatesLinearly()
    {
        var tasks = Messages.Select(m => Task.FromResult((Result<int>)m)).ToArray();

        Assert.InRange(Allocated(() => tasks.MergeResults().GetAwaiter().GetResult()), 0, AllocationBudget);
    }

    [Fact]
    public async Task AsyncGeneric_ManyFailures_KeepsOrder()
    {
        var tasks = Messages.Select(m => Task.FromResult((Result<int>)m));

        var merged = await tasks.MergeResults();

        Assert.True(merged.IsFailure);
        AssertInOrder(merged.ValidationMessages);
    }

    [Fact]
    public async Task AsyncGeneric_AllSuccessful_KeepsValueOrder()
    {
        var tasks = Enumerable.Range(0, Count).Select(i => Task.FromResult(Result.Ok(i)));

        var merged = await tasks.MergeResults();

        Assert.Equal(Enumerable.Range(0, Count), merged.Value);
    }

    [Fact]
    public void MergeResults_EnumeratesTheSourceOnce()
    {
        var enumerations = 0;
        IEnumerable<Result> Source()
        {
            enumerations++;
            yield return Result.Error(Messages[0]);
            yield return Result.Ok();
        }

        var merged = Source().MergeResults();

        Assert.Single(merged.ValidationMessages);
        Assert.Equal(1, enumerations);
    }

    [Fact]
    public void ValidationPipeline_ManyFailingRules_KeepsEveryMessage()
    {
        var pipeline = new JV.ResultUtilities.ValidationPipeline.ValidationPipeline<int>();
        foreach (var message in Messages)
            pipeline.AddRule(_ => Result.Error(message));

        AssertInOrder(pipeline.Validate(0).ValidationMessages);
        Assert.InRange(Allocated(() => pipeline.Validate(0)), 0, AllocationBudget);
    }

    [Fact]
    public void Generic_NullSource_ThrowsArgumentNullException()
    {
        IEnumerable<Result<int>> results = null!;

        Assert.Throws<ArgumentNullException>(() => results.MergeResults());
    }

    [Fact]
    public void Generic_SuccessfulValue_CannotBeMutatedThroughACast()
    {
        var merged = new[] { Result.Ok(1), Result.Ok(2) }.MergeResults();

        var list = Assert.IsAssignableFrom<IList<int>>(merged.Value);
        Assert.Throws<NotSupportedException>(() => list[0] = 99);
        Assert.Equal([1, 2], merged.Value);
    }
}
