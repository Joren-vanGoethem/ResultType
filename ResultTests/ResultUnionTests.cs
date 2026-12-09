using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using JV.ResultUtilities;
using JV.ResultUtilities.Extensions;
using JV.ResultUtilities.ValidationMessage;

namespace ResultTests;

/// <summary>
/// The C# 15 union view <c>result.AsUnion()</c> (issue #56): an exhaustive switch over a result's value or its
/// <see cref="ResultFailure"/>, without boxing, while <see cref="Result{TValue}"/> itself stays as it was.
/// </summary>
public class ResultUnionTests
{
    private static readonly ValidationKeyDefinition NotFound = ValidationKeyDefinition.Create("User.NotFound");
    private static readonly ValidationKeyDefinition Locked = ValidationKeyDefinition.Create("User.Locked");

    private sealed record User(string Name);

    private static string Describe(Result<int> result) => result.AsUnion() switch
    {
        int i => $"value {i}",
        ResultFailure f => $"failure {f.Messages[0].TranslationKey}",
    };

    [Fact]
    public void Switch_OnSuccess_TakesTheValueArm()
        => Assert.Equal("value 42", Describe(Result.Ok(42)));

    [Fact]
    public void Switch_OnFailure_TakesTheFailureArm()
        => Assert.Equal("failure User.NotFound", Describe(Result.Error<int>(NotFound)));

    [Fact]
    public void Switch_OnReferenceValue_TakesTheValueArm()
    {
        var name = Result.Ok(new User("Ada")).AsUnion() switch
        {
            User u => u.Name,
            ResultFailure f => f.Keys[0],
        };

        Assert.Equal("Ada", name);
    }

    [Fact]
    public void ResultFailure_ExposesTheResultsMessagesWithoutCopying()
    {
        Result<int> result = Result.Error(new[] { ValidationMessage.Create(NotFound), ValidationMessage.Create(Locked) });

        Assert.True(result.AsUnion().TryGetValue(out ResultFailure failure));
        Assert.Same(result.ValidationMessages, failure.Messages);
        Assert.Equal(["User.NotFound", "User.Locked"], failure.Keys);
    }

    [Fact]
    public void ResultFailure_HasError_MatchesLikeResultHasError()
    {
        var result = Result.Error<User>(NotFound);

        var answer = result.AsUnion() switch
        {
            ResultFailure f when f.HasError(NotFound) => "404",
            ResultFailure f when f.HasError("User.Locked") => "423",
            ResultFailure => "400",
            User u => u.Name,
        };

        Assert.Equal("404", answer);
        Assert.True(result.AsUnion().TryGetValue(out ResultFailure failure));
        Assert.Equal(result.HasError(NotFound), failure.HasError(NotFound));
        Assert.Equal(result.HasError(Locked), failure.HasError(Locked));
    }

    [Fact]
    public void ResultFailure_HasError_RejectsNullKeys()
    {
        Assert.True(Result.Error<int>(NotFound).AsUnion().TryGetValue(out ResultFailure failure));

        Assert.Throws<ArgumentNullException>(() => failure.HasError((ValidationKeyDefinition)null!));
        Assert.Throws<ArgumentNullException>(() => failure.HasError((string)null!));
    }

    [Fact]
    public void DefaultResultFailure_HasNoMessages()
    {
        var failure = default(ResultFailure);

        Assert.Empty(failure.Messages);
        Assert.Empty(failure.Keys);
        Assert.False(failure.HasError(NotFound));
    }

    [Fact]
    public void SuccessHoldingNull_MatchesTheNullArm()
    {
        var result = Result.Ok<string?>(null);

        var arm = result.AsUnion() switch
        {
            string s => s,
            ResultFailure => "failure",
            null => "null",
        };

        Assert.Equal("null", arm);
        Assert.False(result.AsUnion().HasValue);
        Assert.False(result.AsUnion().TryGetValue(out string? _));
    }

    [Fact]
    public void GenericValue_NeedsANullArmAndMatchesTheValueArm()
    {
        Assert.Equal("T 3", Generic(Result.Ok(3)));
        Assert.Equal("T x", Generic(Result.Ok("x")));
        Assert.Equal("null", Generic(Result.Ok<string?>(null)));
        Assert.Equal("failure", Generic(Result.Error<int>(NotFound)));

        static string Generic<T>(Result<T> result) => result.AsUnion() switch
        {
            T value => $"T {value}",
            ResultFailure => "failure",
            null => "null",
        };
    }

    [Fact]
    public void ResultFailureAsValueType_BothOutcomesMatchTheFailureArm()
    {
        var success = Result.Ok(default(ResultFailure)).AsUnion();
        var failed = Result.Error<ResultFailure>(NotFound).AsUnion();

        Assert.Equal(0, success switch { ResultFailure f => f.Messages.Count });
        Assert.Equal(1, failed switch { ResultFailure f => f.Messages.Count });
        Assert.True(success.TryGetValue(out ResultFailure _));
        Assert.True(failed.TryGetValue(out ResultFailure _));
    }

    [Fact]
    public void ObjectValueType_AFailureIsAlsoAnObject()
    {
        var success = Result.Ok<object>("x").AsUnion();
        var failed = Result.Error<object>(NotFound).AsUnion();

        Assert.False(success.TryGetValue(out ResultFailure _));
        Assert.True(success.TryGetValue(out object? text));
        Assert.Equal("x", text);
        Assert.True(failed.TryGetValue(out ResultFailure _));
        Assert.True(failed.TryGetValue(out object? boxed));
        Assert.IsType<ResultFailure>(boxed);
    }

    [Fact]
    public void DefaultView_MatchesOnlyTheNullArm()
    {
        var view = default(ResultUnion<int>);

        Assert.Equal("null", view switch { int => "int", ResultFailure => "failure", null => "null" });
        Assert.False(view.HasValue);
        Assert.Null(((ResultUnion<int>.IUnionMembers)view).Value);
    }

    [Fact]
    public void Value_OfTheView_AgreesWithTheNonBoxingMembers()
    {
        ResultUnion<int>.IUnionMembers success = Result.Ok(7).AsUnion();
        ResultUnion<int>.IUnionMembers failed = Result.Error<int>(NotFound).AsUnion();

        Assert.Equal(7, success.Value);
        Assert.IsType<ResultFailure>(failed.Value);
        Assert.True(success.HasValue);
        Assert.True(failed.HasValue);
    }

    [Fact]
    public void UnionConversion_BuildsAViewFromACaseValue()
    {
        ResultUnion<int> view = 5;

        Assert.Equal(5, view switch { int i => i, ResultFailure => -1 });
    }

    [Fact]
    public void AsUnion_OnNullResult_Throws()
        => Assert.Throws<ArgumentNullException>(() => ((Result<int>)null!).AsUnion());

    [Fact]
    public void AsUnion_LeavesTheResultAndItsValueGetterAsTheyWere()
    {
        var failed = Result.Error<int>(NotFound);
        _ = failed.AsUnion();

        Assert.True(failed.IsFailure);
        var thrown = Assert.Throws<InvalidOperationException>(() => failed.Value);
        Assert.StartsWith("Cannot access Value on a failed result.", thrown.Message);
    }

    /// <summary>
    /// The JSON shape of <see cref="Result{TValue}"/> is what its base layer writes (the strings below are the output
    /// of fix/serialize-failed-result, b007d38); the view adds nothing to it. Making <see cref="Result{TValue}"/>
    /// itself a union broke it (#57).
    /// </summary>
    [Fact]
    public void Json_OfResult_IsUnchanged()
    {
        var options = new JsonSerializerOptions { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };

        Assert.Equal("""{"Value":42,"IsSuccessful":true,"IsFailure":false,"ValidationMessages":[],"Keys":[]}""",
            JsonSerializer.Serialize(Result.Ok(42), options));
        Assert.Equal("""{"Value":null,"IsSuccessful":true,"IsFailure":false,"ValidationMessages":[],"Keys":[]}""",
            JsonSerializer.Serialize(Result.Ok<string?>(null), options));
        Assert.Equal("""{"IsSuccessful":true,"IsFailure":false,"ValidationMessages":[],"Keys":[]}""",
            JsonSerializer.Serialize(Result.Ok(), options));
        Assert.Equal(
            """{"Value":0,"IsSuccessful":false,"IsFailure":true,"ValidationMessages":[{"TranslationKey":"User.Locked","Parameters":[],"KeyDefinition":{"Key":"User.Locked","TranslationKey":"User.Locked","Parameters":[],"FieldName":null,"Metadata":{},"FieldParameter":null},"RawParameters":[],"NamedParameters":{},"RedactedParameters":[],"RedactedNamedParameters":{},"Field":null,"RedactedField":null}],"Keys":["User.Locked"]}""",
            JsonSerializer.Serialize(Result.Error<int>(Locked), options));
    }
}
