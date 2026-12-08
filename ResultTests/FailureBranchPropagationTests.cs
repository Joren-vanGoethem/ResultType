using JV.ResultUtilities;
using JV.ResultUtilities.Extensions;
using JV.ResultUtilities.ValidationMessage;

namespace ResultTests;

/// <summary>
/// Every combinator must forward a failed source's messages unchanged and never call the delegate.
/// One test per overload, so a regression names the overload that broke.
/// </summary>
public class FailureBranchPropagationTests
{
    private static readonly ValidationKeyDefinition Key = ValidationKeyDefinition
        .Create("error.source")
        .WithStringParameter("message");

    private static Result<int> Failed() => Result.Error<int>(Key, "source failed");

    private static void AssertForwarded<T>(Result<T> result)
    {
        Assert.True(result.IsFailure);
        var message = Assert.Single(result.ValidationMessages);
        Assert.Equal("error.source", message.TranslationKey);
        Assert.Equal("source failed", message.Parameters[0]);
    }

    private static T Unreachable<T>() => throw new InvalidOperationException("delegate must not run on a failed result");

    [Fact]
    public void Map_FailedResult_ForwardsMessages() =>
        AssertForwarded(Failed().Map(_ => Unreachable<string>()));

    [Fact]
    public void Bind_FailedResult_ForwardsMessages() =>
        AssertForwarded(Failed().Bind(_ => Unreachable<Result<string>>()));

    [Fact]
    public async Task MapAsync_OnTask_FailedResult_ForwardsMessages() =>
        AssertForwarded(await Task.FromResult(Failed()).MapAsync(_ => Unreachable<Task<string>>()));

    [Fact]
    public async Task MapAsync_OnResult_FailedResult_ForwardsMessages() =>
        AssertForwarded(await Failed().MapAsync(_ => Unreachable<Task<string>>()));

    [Fact]
    public async Task BindAsync_OnTask_FailedResult_ForwardsMessages() =>
        AssertForwarded(await Task.FromResult(Failed()).BindAsync(_ => Unreachable<Task<Result<string>>>()));

    [Fact]
    public async Task BindAsync_OnResult_FailedResult_ForwardsMessages() =>
        AssertForwarded(await Failed().BindAsync(_ => Unreachable<Task<Result<string>>>()));

    [Fact]
    public async Task BindSync_FailedResult_ForwardsMessages() =>
        AssertForwarded(await Task.FromResult(Failed()).BindSync(_ => Unreachable<Result<string>>()));

    [Fact]
    public async Task MapSync_FailedResult_ForwardsMessages() =>
        AssertForwarded(await Task.FromResult(Failed()).MapSync(_ => Unreachable<string>()));

    [Fact]
    public void Create_NullElementWithDefault_UsesDefault()
    {
        var key = ValidationKeyDefinition.Create("k")
            .WithStringParameter("name", "Guest")
            .WithIntParameter("age");

        var message = ValidationMessage.Create(key, null, 30);

        Assert.Equal(["Guest", "30"], message.Parameters);
    }

    [Fact]
    public void CreateLenient_NullElement_BecomesEmptyString()
    {
        var message = ValidationMessage.CreateLenient(ValidationKeyDefinition.Create("k"), "a", null);

        Assert.Equal(["a", ""], message.Parameters);
    }
}
