using JV.ResultUtilities;
using JV.ResultUtilities.Extensions;
using JV.ResultUtilities.ValidationMessage;

namespace ResultTests;

/// <summary>
/// The token-aware overloads of the async extensions: each delegate receives the token passed in, and a
/// cancelled token throws before the delegate runs. The binding tests prove that the call shapes that
/// compiled before (lambdas, method groups, typed delegates, named arguments) still bind to the token-less
/// overloads, and that adding a token is the only way to reach the token-aware ones.
/// </summary>
public class AsyncExtensionsCancellationTests
{
    private static readonly ValidationKeyDefinition Failed = ValidationKeyDefinition.Create("Test.Failed");
    private static readonly CancellationToken Cancelled = new(canceled: true);

    /// <summary>Records the token every delegate receives.</summary>
    public sealed class TokenProbe
    {
        public List<CancellationToken> Seen { get; } = [];

        public Task<T> Echo<T>(T value, CancellationToken cancellationToken)
        {
            Seen.Add(cancellationToken);
            return Task.FromResult(value);
        }

        public Task<Result<T>> EchoResult<T>(T value, CancellationToken cancellationToken)
        {
            Seen.Add(cancellationToken);
            return Task.FromResult(Result.Ok(value));
        }

        public Task Touch<T>(T _, CancellationToken cancellationToken)
        {
            Seen.Add(cancellationToken);
            return Task.CompletedTask;
        }
    }

    /// <summary>A method group with both arities, so overload resolution has to pick one.</summary>
    private sealed class OverloadedDoubler
    {
        public int TokenlessCalls { get; private set; }
        public int TokenAwareCalls { get; private set; }

        public Task<int> Double(int value)
        {
            TokenlessCalls++;
            return Task.FromResult(value * 2);
        }

        public Task<int> Double(int value, CancellationToken cancellationToken)
        {
            TokenAwareCalls++;
            return Task.FromResult(value * 2);
        }
    }

    #region Tokens flow through each overload

    [Fact]
    public async Task MapAsync_Result_PassesToken()
    {
        var probe = new TokenProbe();
        using var cts = new CancellationTokenSource();

        var result = await Result.Ok(2).MapAsync(probe.Echo, cts.Token);

        Assert.Equal(2, result.Value);
        Assert.Equal([cts.Token], probe.Seen);
    }

    [Fact]
    public async Task MapAsync_Task_PassesToken()
    {
        var probe = new TokenProbe();
        using var cts = new CancellationTokenSource();

        var result = await Task.FromResult(Result.Ok(2)).MapAsync(probe.Echo, cts.Token);

        Assert.Equal(2, result.Value);
        Assert.Equal([cts.Token], probe.Seen);
    }

    [Fact]
    public async Task BindAsync_Result_PassesToken()
    {
        var probe = new TokenProbe();
        using var cts = new CancellationTokenSource();

        var result = await Result.Ok(2).BindAsync(probe.EchoResult, cts.Token);

        Assert.Equal(2, result.Value);
        Assert.Equal([cts.Token], probe.Seen);
    }

    [Fact]
    public async Task BindAsync_Task_PassesToken()
    {
        var probe = new TokenProbe();
        using var cts = new CancellationTokenSource();

        var result = await Task.FromResult(Result.Ok(2)).BindAsync(probe.EchoResult, cts.Token);

        Assert.Equal(2, result.Value);
        Assert.Equal([cts.Token], probe.Seen);
    }

    [Fact]
    public async Task DoAsync_Result_PassesToken()
    {
        var probe = new TokenProbe();
        using var cts = new CancellationTokenSource();

        var result = await Result.Ok(2).DoAsync(probe.Touch, cts.Token);

        Assert.Equal(2, result.Value);
        Assert.Equal([cts.Token], probe.Seen);
    }

    [Fact]
    public async Task DoAsync_Task_PassesToken()
    {
        var probe = new TokenProbe();
        using var cts = new CancellationTokenSource();

        var result = await Task.FromResult(Result.Ok(2)).DoAsync(probe.Touch, cts.Token);

        Assert.Equal(2, result.Value);
        Assert.Equal([cts.Token], probe.Seen);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MatchAsync_Result_PassesTokenToTheBranchThatRuns(bool succeed)
    {
        var probe = new TokenProbe();
        using var cts = new CancellationTokenSource();
        var result = succeed ? Result.Ok(2) : Result.Error<int>(Failed);

        var matched = await result.MatchAsync(probe.Echo, (_, ct) => probe.Echo(-1, ct), cts.Token);

        Assert.Equal(succeed ? 2 : -1, matched);
        Assert.Equal([cts.Token], probe.Seen);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MatchAsync_TaskOfResultT_PassesTokenToTheBranchThatRuns(bool succeed)
    {
        var probe = new TokenProbe();
        using var cts = new CancellationTokenSource();
        var result = Task.FromResult(succeed ? Result.Ok(2) : Result.Error<int>(Failed));

        var matched = await result.MatchAsync(probe.Echo, (_, ct) => probe.Echo(-1, ct), cts.Token);

        Assert.Equal(succeed ? 2 : -1, matched);
        Assert.Equal([cts.Token], probe.Seen);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MatchAsync_TaskOfResult_PassesTokenToTheBranchThatRuns(bool succeed)
    {
        var probe = new TokenProbe();
        using var cts = new CancellationTokenSource();
        var result = Task.FromResult(succeed ? Result.Ok() : Result.Error(Failed));

        var matched = await result.MatchAsync(ct => probe.Echo(1, ct), (_, ct) => probe.Echo(-1, ct), cts.Token);

        Assert.Equal(succeed ? 1 : -1, matched);
        Assert.Equal([cts.Token], probe.Seen);
    }

    [Fact]
    public async Task TraverseAllAsync_PassesTokenToEveryItem()
    {
        var probe = new TokenProbe();
        using var cts = new CancellationTokenSource();

        var result = await new[] { 1, 2 }.TraverseAllAsync(probe.EchoResult, cts.Token);

        Assert.Equal([1, 2], result.Value);
        Assert.Equal([cts.Token, cts.Token], probe.Seen);
    }

    [Fact]
    public async Task TraverseAllParallelAsync_PassesTokenToEveryItem()
    {
        var probe = new TokenProbe();
        using var cts = new CancellationTokenSource();

        var result = await new[] { 1, 2 }.TraverseAllParallelAsync(probe.EchoResult, cts.Token);

        Assert.Equal([1, 2], result.Value);
        Assert.Equal([cts.Token, cts.Token], probe.Seen);
    }

    [Fact]
    public async Task TraversePartialWithErrorsAsync_PassesTokenToEveryItem()
    {
        var probe = new TokenProbe();
        using var cts = new CancellationTokenSource();

        var (results, errors) = await new[] { 1, 2 }.TraversePartialWithErrorsAsync(probe.EchoResult, cts.Token);

        Assert.Equal([1, 2], results.Value);
        Assert.Empty(errors);
        Assert.Equal([cts.Token, cts.Token], probe.Seen);
    }

    [Fact]
    public async Task TraversePartialWithErrorsParallelAsync_PassesTokenToEveryItem()
    {
        var probe = new TokenProbe();
        using var cts = new CancellationTokenSource();

        var (results, errors) =
            await new[] { 1, 2 }.TraversePartialWithErrorsParallelAsync(probe.EchoResult, cts.Token);

        Assert.Equal([1, 2], results.Value);
        Assert.Empty(errors);
        Assert.Equal([cts.Token, cts.Token], probe.Seen);
    }

    [Fact]
    public async Task Chain_AsDocumented_PassesTheTokenToEveryStep()
    {
        var probe = new TokenProbe();
        using var cts = new CancellationTokenSource();
        var ct = cts.Token;

        var matched = await Result.Ok(1)
            .MapAsync((x, ct) => probe.Echo(x + 1, ct), ct)
            .BindAsync((x, ct) => probe.EchoResult(x + 1, ct), ct)
            .DoAsync((x, ct) => probe.Touch(x, ct), ct)
            .MatchAsync(
                onSuccess: x => x,
                onFailure: _ => 0);

        Assert.Equal(3, matched);
        Assert.Equal([ct, ct, ct], probe.Seen);
    }

    #endregion

    #region A cancelled token stops before the delegate runs

    public static TheoryData<string, Func<TokenProbe, Task>> CancelledCalls => new()
    {
        { "MapAsync(Result)", p => Result.Ok(1).MapAsync(p.Echo, Cancelled) },
        { "MapAsync(Task)", p => Task.FromResult(Result.Ok(1)).MapAsync(p.Echo, Cancelled) },
        { "BindAsync(Result)", p => Result.Ok(1).BindAsync(p.EchoResult, Cancelled) },
        { "BindAsync(Task)", p => Task.FromResult(Result.Ok(1)).BindAsync(p.EchoResult, Cancelled) },
        { "DoAsync(Result)", p => Result.Ok(1).DoAsync(p.Touch, Cancelled) },
        { "DoAsync(Task)", p => Task.FromResult(Result.Ok(1)).DoAsync(p.Touch, Cancelled) },
        { "MatchAsync(Result<T>)", p => Result.Ok(1).MatchAsync(p.Echo, (_, ct) => p.Echo(0, ct), Cancelled) },
        {
            "MatchAsync(Task<Result<T>>)",
            p => Task.FromResult(Result.Ok(1)).MatchAsync(p.Echo, (_, ct) => p.Echo(0, ct), Cancelled)
        },
        {
            "MatchAsync(Task<Result>)",
            p => Task.FromResult(Result.Ok()).MatchAsync(ct => p.Echo(1, ct), (_, ct) => p.Echo(0, ct), Cancelled)
        },
        { "TraverseAllAsync", p => new[] { 1 }.TraverseAllAsync(p.EchoResult, Cancelled) },
        { "TraverseAllParallelAsync", p => new[] { 1 }.TraverseAllParallelAsync(p.EchoResult, Cancelled) },
        { "TraversePartialWithErrorsAsync", p => new[] { 1 }.TraversePartialWithErrorsAsync(p.EchoResult, Cancelled) },
        {
            "TraversePartialWithErrorsParallelAsync",
            p => new[] { 1 }.TraversePartialWithErrorsParallelAsync(p.EchoResult, Cancelled)
        },
    };

    [Theory]
    [MemberData(nameof(CancelledCalls))]
    public async Task TokenAwareOverload_CancelledToken_ThrowsWithoutRunningTheDelegate(
        string overload, Func<TokenProbe, Task> call)
    {
        var probe = new TokenProbe();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call(probe));

        Assert.True(probe.Seen.Count == 0, $"{overload} ran its delegate after cancellation.");
    }

    [Fact]
    public async Task TraverseAllAsync_TokenCancelledMidway_StopsBeforeTheNextItem()
    {
        using var cts = new CancellationTokenSource();
        var visited = new List<int>();

        var traversal = new[] { 1, 2, 3 }.TraverseAllAsync(async (item, _) =>
        {
            visited.Add(item);
            await cts.CancelAsync();
            return Result.Ok(item);
        }, cts.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => traversal);
        Assert.Equal([1], visited);
    }

    [Fact]
    public async Task TraverseAllParallelAsync_TransformThrowingSynchronously_LeavesNoUnobservedFault()
    {
        var unobserved = await UnobservedTaskProbe.LateFaultWasUnobservedAsync<Result<int>>(body =>
            new[] { 1, 2 }.TraverseAllParallelAsync((item, _) => body(item), CancellationToken.None));

        Assert.False(unobserved, "A transform that threw synchronously abandoned one that had already started.");
    }

    [Fact]
    public async Task TraversePartialWithErrorsParallelAsync_TransformThrowingSynchronously_LeavesNoUnobservedFault()
    {
        var unobserved = await UnobservedTaskProbe.LateFaultWasUnobservedAsync<Result<int>>(body =>
            new[] { 1, 2 }.TraversePartialWithErrorsParallelAsync(body));

        Assert.False(unobserved, "A transform that threw synchronously abandoned one that had already started.");
    }

    [Fact]
    public async Task MapAsync_FailedResult_ReturnsFailureEvenWhenCancelled()
    {
        var probe = new TokenProbe();

        var result = await Result.Error<int>(Failed).MapAsync(probe.Echo, Cancelled);

        Assert.True(result.IsFailure);
        Assert.Empty(probe.Seen);
    }

    #endregion

    #region Existing call shapes bind to the token-less overloads

    [Fact]
    public async Task MapAsync_OverloadedMethodGroup_BindsByArgumentCount()
    {
        var doubler = new OverloadedDoubler();

        var withoutToken = await Result.Ok(2).MapAsync(doubler.Double);
        var withToken = await Result.Ok(2).MapAsync(doubler.Double, CancellationToken.None);

        Assert.Equal(4, withoutToken.Value);
        Assert.Equal(4, withToken.Value);
        Assert.Equal(1, doubler.TokenlessCalls);
        Assert.Equal(1, doubler.TokenAwareCalls);
    }

    [Fact]
    public async Task TraverseAllAsync_LambdaArity_SelectsTheOverload()
    {
        var doubler = new OverloadedDoubler();

        await new[] { 1, 2 }.TraverseAllAsync(async x => Result.Ok(await doubler.Double(x)));
        await new[] { 1, 2 }.TraverseAllAsync(async (x, ct) => Result.Ok(await doubler.Double(x, ct)),
            CancellationToken.None);

        Assert.Equal(2, doubler.TokenlessCalls);
        Assert.Equal(2, doubler.TokenAwareCalls);
    }

    [Fact]
    public async Task ExistingLambdaShapes_StillCompileAndKeepTheirResultTypes()
    {
        Func<int, Task<int>> typedMapper = x => Task.FromResult(x + 1);

        Result<int> expression = await Result.Ok(1).MapAsync(x => Task.FromResult(x + 1));
        Result<int> asyncLambda = await Result.Ok(1).MapAsync(async x =>
        {
            await Task.Yield();
            return x + 1;
        });
        Result<int> typed = await Task.FromResult(Result.Ok(1)).MapAsync(typedMapper);
        Result<int> named = await Result.Ok(1).BindAsync(binder: x => Task.FromResult(Result.Ok(x + 1)));
        Result<int> done = await Task.FromResult(Result.Ok(2)).DoAsync(_ => Task.CompletedTask);
        int matchedAsync = await Task.FromResult(Result.Ok(1))
            .MatchAsync(x => Task.FromResult(x + 1), _ => Task.FromResult(0));
        int matchedSync = await Task.FromResult(Result.Ok(1)).MatchAsync(x => x + 1, _ => 0);
        int matchedPlain = await Task.FromResult(Result.Ok())
            .MatchAsync(() => Task.FromResult(2), _ => Task.FromResult(0));
        Result<IEnumerable<int>> traversed =
            await new[] { 1 }.TraverseAllParallelAsync(x => Task.FromResult(Result.Ok(x + 1)));

        Assert.All([expression.Value, asyncLambda.Value, typed.Value, named.Value, done.Value,
            matchedAsync, matchedSync, matchedPlain, traversed.Value.Single()], value => Assert.Equal(2, value));
    }

    #endregion
}
