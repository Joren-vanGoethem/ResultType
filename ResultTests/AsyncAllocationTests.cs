using JV.ResultUtilities;
using JV.ResultUtilities.Extensions;
using JV.ResultUtilities.Validation;

namespace ResultTests;

/// <summary>
/// Pins what the async combinators, traversals and validation allocate per call when every task is
/// already complete (issue #53). The token-less overloads used to wrap the delegate in a closure and await
/// a second async method, and the parallel traversals ran every item in its own async lambda; each budget
/// below is what v11.0.0 allocated for the same call, which that shape exceeded.
/// </summary>
/// <remarks>
/// Completed tasks keep the whole call on the test thread, so the per-thread counter measures all of it.
/// The first budget holds for an optimized build of the library, as shipped. A Debug build allocates every
/// async state machine on the heap, so the second budget is what this implementation allocates there; the
/// shape before the fix exceeded it as well, so the tests guard the Debug build the CI runs too.
/// Each limit allows <see cref="HeadroomPercent"/> above its budget, so a runtime that grows an object header or
/// a task by a few bytes does not fail the build. The shape before the fix exceeds every limit, by at least
/// 8 B (MapAsync and BindAsync in Debug: 360 B against 352 B).
/// </remarks>
public class AsyncAllocationTests
{
    private const int Calls = 1_000;
    private const int Value = 1_000; // outside the range Task.FromResult caches, like real values
    private const int HeadroomPercent = 5;

    private static readonly bool LibraryIsOptimized = !typeof(Result).Assembly
        .GetCustomAttributes(typeof(System.Diagnostics.DebuggableAttribute), false)
        .Cast<System.Diagnostics.DebuggableAttribute>()
        .Any(attribute => attribute.IsJITOptimizerDisabled);

    private static readonly Func<int, Task<int>> Map = x => Task.FromResult(x + 1);
    private static readonly Func<int, Task<Result<int>>> Bind = x => Task.FromResult(Result.Ok(x * 2));
    private static readonly Func<int, Task> Act = _ => Task.CompletedTask;
    private static readonly Func<int, CancellationToken, Task<int>> MapWithToken = (x, _) => Task.FromResult(x + 1);
    private static readonly Func<int, CancellationToken, Task<Result<int>>> BindWithToken =
        (x, _) => Task.FromResult(Result.Ok(x * 2));
    private static readonly Func<int, CancellationToken, Task> ActWithToken = (_, _) => Task.CompletedTask;
    private static readonly Func<int, Task<Result<int>>> Transform = x => Task.FromResult(Result.Ok(x));
    private static readonly int[] Items = Enumerable.Range(Value, 100).ToArray();

    public sealed class Person
    {
        public string Name { get; init; } = "Bob";
        public int Age { get; init; } = 30;
    }

    private sealed class PersonValidator : AbstractValidator<Person>
    {
        public PersonValidator(bool shortCircuit)
        {
            ShortCircuit = shortCircuit;
            RuleFor(p => p.Name).NotEmpty().MaxLength(10);
            RuleFor(p => p.Age).MustAsync(age => Task.FromResult(age > 0));
            RuleFor(p => p.Age).MustAsync(age => Task.FromResult(age < 150));
        }
    }

    /// <summary>Average bytes one call allocates on this thread, after a warm-up that JITs the path.</summary>
    private static long AllocatedPerCall(Func<Task> call)
    {
        for (var i = 0; i < Calls; i++)
            call().GetAwaiter().GetResult();

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < Calls; i++)
            call().GetAwaiter().GetResult();

        return (GC.GetAllocatedBytesForCurrentThread() - before) / Calls;
    }

    /// <param name="budget">The v11.0.0 figure for an optimized build.</param>
    /// <param name="debugBudget">What the path allocates in a Debug build of the library.</param>
    private static void AssertWithinBudget(Func<Task> call, long budget, long debugBudget)
    {
        var allocated = AllocatedPerCall(call);
        var target = LibraryIsOptimized ? budget : debugBudget;
        var limit = target + target * HeadroomPercent / 100;

        Assert.True(allocated <= limit,
            $"Allocated {allocated} B per call; the budget is {target} B plus {HeadroomPercent}% headroom ({limit} B).");
    }

    [Fact]
    public void MapAsync_CompletedResult_AllocatesNoMoreThanV11()
        => AssertWithinBudget(() => Result.Ok(Value).MapAsync(Map), 208, 336);

    [Fact]
    public void BindAsync_CompletedResult_AllocatesNoMoreThanV11()
        => AssertWithinBudget(() => Result.Ok(Value).BindAsync(Bind), 208, 336);

    [Fact]
    public void MapBind_Chain_AllocatesNoMoreThanV11()
        => AssertWithinBudget(() => Result.Ok(Value).MapAsync(Map).BindAsync(Bind), 384, 640);

    [Fact]
    public void MapBindDo_Chain_AllocatesNoMoreThanV11()
        => AssertWithinBudget(() => Result.Ok(Value).MapAsync(Map).BindAsync(Bind).DoAsync(Act), 456, 832);

    [Fact]
    public void MapBindDo_TokenAwareChain_CostsTheSameAsTheTokenlessOne()
        => AssertWithinBudget(() => Result.Ok(Value)
            .MapAsync(MapWithToken, CancellationToken.None)
            .BindAsync(BindWithToken, CancellationToken.None)
            .DoAsync(ActWithToken, CancellationToken.None), 456, 832);

    [Fact]
    public void TraverseAllAsync_HundredItems_AllocatesNoMoreThanV11()
        => AssertWithinBudget(() => Items.TraverseAllAsync(Transform), 11_752, 11_864);

    [Fact]
    public void TraverseAllParallelAsync_HundredItems_AllocatesNoMoreThanV11()
        => AssertWithinBudget(() => Items.TraverseAllParallelAsync(Transform), 15_696, 14_472);

    [Fact]
    public void ValidateAsync_OneSyncAndTwoAsyncRules_AllocatesNoMoreThanV11()
    {
        var validator = new PersonValidator(shortCircuit: false);
        var person = new Person();

        AssertWithinBudget(() => validator.ValidateAsync(person), 784, 968);
    }

    [Fact]
    public void ValidateAsync_ShortCircuit_AllocatesNoMoreThanV11()
    {
        var validator = new PersonValidator(shortCircuit: true);
        var person = new Person();

        AssertWithinBudget(() => validator.ValidateAsync(person), 400, 704);
    }
}
