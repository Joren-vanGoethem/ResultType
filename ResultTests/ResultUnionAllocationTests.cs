using JV.ResultUtilities;
using JV.ResultUtilities.Extensions;
using JV.ResultUtilities.ValidationMessage;

namespace ResultTests;

/// <summary>
/// Matching a <c>Result&lt;int&gt;</c> through <c>AsUnion()</c> allocates nothing (issue #56): the compiler calls
/// the view's <c>TryGetValue(out int)</c> and <c>TryGetValue(out ResultFailure)</c> instead of boxing into <c>Value</c>.
/// </summary>
/// <remarks>
/// Unlike <see cref="AsyncAllocationTests"/> there is no separate Debug budget: the view does not box even in
/// unoptimized code, so the limit is 0 B in every build and at every JIT tier.
/// </remarks>
public class ResultUnionAllocationTests
{
    private const int Calls = 1_000;

    private static readonly Result<int> Success = Result.Ok(1_000);
    private static readonly Result<int> Failed = Result.Error<int>(ValidationKeyDefinition.Create("Item.NotFound"));

    private static int Match(Result<int> result) => result.AsUnion() switch
    {
        int value => value,
        ResultFailure failure => failure.Messages.Count,
    };

    private static int MatchWithNullArm(Result<int> result) => result.AsUnion() switch
    {
        int value => value,
        ResultFailure failure => failure.Messages.Count,
        null => -1,
    };

    /// <summary>Bytes <paramref name="match"/> allocates over <see cref="Calls"/> calls, after a warm-up.</summary>
    private static long AllocatedOver(Func<Result<int>, int> match, Result<int> result)
    {
        var sum = 0L;
        for (var i = 0; i < Calls; i++)
            sum += match(result);

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < Calls; i++)
            sum += match(result);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        GC.KeepAlive(sum);
        return allocated;
    }

    [Fact]
    public void Match_OnSuccess_AllocatesNothing()
        => Assert.Equal(0, AllocatedOver(Match, Success));

    [Fact]
    public void Match_OnFailure_AllocatesNothing()
        => Assert.Equal(0, AllocatedOver(Match, Failed));

    [Fact]
    public void Match_WithNullArm_AllocatesNothing()
    {
        Assert.Equal(0, AllocatedOver(MatchWithNullArm, Success));
        Assert.Equal(0, AllocatedOver(MatchWithNullArm, Failed));
    }
}
