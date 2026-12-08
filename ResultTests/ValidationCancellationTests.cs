using JV.ResultUtilities;
using JV.ResultUtilities.Extensions;
using JV.ResultUtilities.Validation;
using JV.ResultUtilities.ValidationPipeline;

namespace ResultTests;

public class ValidationCancellationTests
{
    private static readonly TimeSpan SlowRuleDuration = TimeSpan.FromSeconds(5);

    private record Model(string Name);

    /// <summary>
    /// One slow rule that signals when it starts and then waits on its token, so a test can cancel
    /// while the rule is running. A second, token-less rule proves the old overload still registers.
    /// </summary>
    private sealed class SlowValidator : AbstractValidator<Model>
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationToken SeenToken { get; private set; }
        public int RuleRuns { get; private set; }

        public SlowValidator(bool shortCircuit)
        {
            ShortCircuit = shortCircuit;
            RuleFor(x => x.Name).MustAsync(name => Task.FromResult(name.Length > 0));
            RuleFor(x => x.Name).MustAsync(WaitForCancellation);
        }

        private async Task<bool> WaitForCancellation(string name, CancellationToken cancellationToken)
        {
            RuleRuns++;
            SeenToken = cancellationToken;
            Started.SetResult();
            // Bounded, so a token that never arrives fails the test instead of hanging the run.
            await Task.Delay(SlowRuleDuration, cancellationToken);
            return true;
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ValidateAsync_CancelledWhileSlowRuleRuns_RuleSeesCancelledTokenAndThrows(bool shortCircuit)
    {
        var validator = new SlowValidator(shortCircuit);
        using var cts = new CancellationTokenSource();

        var validation = validator.ValidateAsync(new Model("John"), cts.Token);
        await validator.Started.Task;
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => validation);
        Assert.Equal(cts.Token, validator.SeenToken);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ValidateAsync_PreCancelledToken_ThrowsBeforeAnyAsyncRuleRuns(bool shortCircuit)
    {
        var validator = new SlowValidator(shortCircuit);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => validator.ValidateAsync(new Model("John"), new CancellationToken(canceled: true)));

        Assert.Equal(0, validator.RuleRuns);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Pipeline_PreCancelledToken_ThrowsBeforeAnyAsyncRuleRuns(bool shortCircuit)
    {
        var runs = 0;
        var pipeline = new ValidationPipeline<string> { ShortCircuit = shortCircuit }
            .AddRule(_ => Result.Ok())
            .AddRule(_ =>
            {
                runs++;
                return Task.FromResult(Result.Ok());
            })
            .AddRule((_, _) =>
            {
                runs++;
                return Task.FromResult(Result.Ok());
            });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => pipeline.ValidateAsync("abc", new CancellationToken(canceled: true)));

        Assert.Equal(0, runs);
    }

    [Fact]
    public async Task Pipeline_ShortCircuit_ChecksTokenBeforeEachAsyncRule()
    {
        using var cts = new CancellationTokenSource();
        var secondRuleRan = false;
        var pipeline = new ValidationPipeline<string> { ShortCircuit = true }
            .AddRule(async (_, _) =>
            {
                await cts.CancelAsync();
                return Result.Ok();
            })
            .AddRule((_, _) =>
            {
                secondRuleRan = true;
                return Task.FromResult(Result.Ok());
            });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pipeline.ValidateAsync("abc", cts.Token));

        Assert.False(secondRuleRan);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Pipeline_TokenAwareRule_ReceivesTheTokenPassedToValidateAsync(bool shortCircuit)
    {
        using var cts = new CancellationTokenSource();
        CancellationToken seen = default;
        var pipeline = new ValidationPipeline<string> { ShortCircuit = shortCircuit }
            .AddRule((_, cancellationToken) =>
            {
                seen = cancellationToken;
                return Task.FromResult(Result.Ok());
            });

        var result = await pipeline.ValidateAsync("abc", cts.Token);

        Assert.True(result.IsSuccessful);
        Assert.Equal(cts.Token, seen);
    }

    [Fact]
    public async Task Pipeline_OnlySyncRules_IgnoresCancelledToken()
    {
        var pipeline = new ValidationPipeline<string>().AddRule(_ => Result.Ok());

        var result = await pipeline.ValidateAsync("abc", new CancellationToken(canceled: true));

        Assert.True(result.IsSuccessful);
    }

    [Fact]
    public async Task ValidateObjectAsync_PassesTokenToRules()
    {
        var validator = new SlowValidator(shortCircuit: false);
        using var cts = new CancellationTokenSource();

        var validation = ((IValidator)validator).ValidateObjectAsync(new Model("John"), cts.Token);
        await validator.Started.Task;
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => validation);
        Assert.Equal(cts.Token, validator.SeenToken);
    }

    [Fact]
    public async Task ValidateAsync_WithoutToken_PassesNoneToRules()
    {
        CancellationToken seen = new(canceled: true);
        var pipeline = new ValidationPipeline<string>()
            .AddRule((_, cancellationToken) =>
            {
                seen = cancellationToken;
                return Task.FromResult(Result.Ok());
            });

        await pipeline.ValidateAsync("abc");

        Assert.Equal(CancellationToken.None, seen);
    }

    [Fact]
    public async Task Pipeline_ParallelRuleThrowingSynchronously_LeavesNoUnobservedFault()
    {
        var unobserved = await UnobservedTaskProbe.LateFaultWasUnobservedAsync<Result>(body =>
            new ValidationPipeline<string>()
                .AddRule((_, _) => body(1))
                .AddRule((_, _) => body(2))
                .ValidateAsync("abc", CancellationToken.None));

        Assert.False(unobserved, "A rule that threw synchronously abandoned a rule that had already started.");
    }

    #region Method-group call shapes

    /// <summary>Records the token its one token-aware rule receives.</summary>
    private sealed class RecordingValidator : AbstractValidator<Model>
    {
        public List<CancellationToken> Seen { get; } = [];

        public RecordingValidator()
        {
            RuleFor(x => x.Name).MustAsync((_, cancellationToken) =>
            {
                Seen.Add(cancellationToken);
                return Task.FromResult(true);
            });
        }
    }

    /// <summary>Implements only the token-aware member; the token-less one is the interface default.</summary>
    private sealed class TokenOnlyValidator : IValidator
    {
        public CancellationToken? SeenToken { get; private set; }

        public Type ValidatedType => typeof(Model);

        public ResultType ValidateObject(object instance) => Result.Ok();

        public Task<ResultType> ValidateObjectAsync(object instance, CancellationToken cancellationToken)
        {
            SeenToken = cancellationToken;
            return Task.FromResult<ResultType>(Result.Ok());
        }
    }

    private static readonly Model[] Models = [new("a"), new("b")];

    [Fact]
    public async Task ValidateAsync_AsMethodGroup_BindsToTheTokenlessOverload()
    {
        var validator = new RecordingValidator();
        var pipeline = new ValidationPipeline<Model>().AddRule((_, _) => Task.FromResult(Result.Ok()));

        Func<Model, Task<Result<Model>>> fromValidator = validator.ValidateAsync;
        Func<Model, Task<Result<Model>>> fromPipeline = pipeline.ValidateAsync;
        Func<object, Task<ResultType>> fromInterface = ((IValidator)validator).ValidateObjectAsync;

        Assert.True((await fromValidator(Models[0])).IsSuccessful);
        Assert.True((await fromPipeline(Models[0])).IsSuccessful);
        Assert.True((await fromInterface(Models[0])).IsSuccessful);
        Assert.Equal([CancellationToken.None, CancellationToken.None], validator.Seen);
    }

    [Fact]
    public async Task ValidateAsync_AsMethodGroup_ComposesWithTraverseAndSelect()
    {
        var validator = new RecordingValidator();

        Result<IEnumerable<Model>> traversed = await Models.TraverseAllAsync(validator.ValidateAsync);
        Result<Model>[] selected = await Task.WhenAll(Models.Select(validator.ValidateAsync));

        Assert.Equal(Models, traversed.Value);
        Assert.All(selected, result => Assert.True(result.IsSuccessful));
        Assert.All(validator.Seen, token => Assert.Equal(CancellationToken.None, token));
    }

    [Fact]
    public async Task ValidateAsync_AsMethodGroupWithToken_BindsToTheTokenAwareTraversal()
    {
        var validator = new RecordingValidator();
        using var cts = new CancellationTokenSource();

        var traversed = await Models.TraverseAllAsync(validator.ValidateAsync, cts.Token);

        Assert.Equal(Models, traversed.Value);
        Assert.Equal([cts.Token, cts.Token], validator.Seen);
    }

    [Fact]
    public async Task ValidateObjectAsync_InterfaceDefault_PassesNoneToTheTokenAwareMember()
    {
        IValidator validator = new TokenOnlyValidator();

        var result = await validator.ValidateObjectAsync(new Model("a"));

        Assert.True(result.IsSuccessful);
        Assert.Equal(CancellationToken.None, ((TokenOnlyValidator)validator).SeenToken);
    }

    #endregion
}
