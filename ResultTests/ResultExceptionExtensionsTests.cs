using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using JV.ResultUtilities;
using JV.ResultUtilities.Exceptions;
using JV.ResultUtilities.Extensions;
using JV.ResultUtilities.ValidationMessage;

namespace ResultTests;

/// <summary>
/// Pins issue #43 for exceptions: <see cref="ResultException.Extensions"/>, <c>failure.ThrowIfFailure(extensions)</c>
/// and <c>failure.ToException().WithExtension(name, value)</c>.
/// </summary>
public class ResultExceptionExtensionsTests
{
    private static readonly ValidationKeyDefinition NotReady = ValidationKeyDefinition.Create("Api.NotReady");

    public static TheoryData<string> ReservedNames => new(
        "type", "title", "status", "detail", "instance", "traceId", "requestId", "errors", "validation", "code", "Status", "TRACEID");

    [Fact]
    public void EveryExistingConstructor_HasNoExtensions()
    {
        var message = ValidationMessage.Create(NotReady);
        ResultException[] exceptions =
        [
            new(Result.Error(NotReady)), new(message), new([message]), new((IList<ValidationMessage>)[message]),
            new((IEnumerable<ValidationMessage>)[message]), new(NotReady),
        ];

        Assert.All(exceptions, e => Assert.Empty(e.Extensions));
    }

    [Fact]
    public void ThrowIfFailure_WithAnAnonymousObject_CarriesItsPropertiesAsExtensions()
    {
        var readiness = new[] { "database: ok", "search: starting" };

        var error = Assert.Throws<ResultException>(() => Result.Error(NotReady).ThrowIfFailure(new { readiness, attempt = 2 }));

        Assert.Equal(["readiness", "attempt"], error.Extensions.Keys);
        Assert.Same(readiness, error.Extensions["readiness"]);
        Assert.Equal(2, error.Extensions["attempt"]);
        Assert.Equal(["Api.NotReady"], error.Keys);
    }

    [Fact]
    public void ThrowIfFailure_OnAGenericResult_CarriesTheExtensions()
    {
        Result<int> failure = Result.Error<int>(NotReady);

        var error = Assert.Throws<ResultException>(() => failure.ThrowIfFailure(new { retryable = true }));

        Assert.Equal(true, error.Extensions["retryable"]);
    }

    [Fact]
    public void ThrowIfFailure_WithADictionary_CopiesItsEntries_WhateverItsStaticType()
    {
        var dictionary = new Dictionary<string, object?> { ["readiness"] = "starting", ["note"] = null };
        IReadOnlyDictionary<string, object?> readOnly = dictionary;

        var fromDictionary = Assert.Throws<ResultException>(() => Result.Error(NotReady).ThrowIfFailure(dictionary));
        var fromReadOnly = Assert.Throws<ResultException>(() => Result.Error(NotReady).ThrowIfFailure(readOnly));
        dictionary["readiness"] = "changed later";

        Assert.Equal("starting", fromDictionary.Extensions["readiness"]);
        Assert.Equal("starting", fromReadOnly.Extensions["readiness"]);
        Assert.Null(fromReadOnly.Extensions["note"]);
        Assert.Equal(2, fromReadOnly.Extensions.Count);
    }

    [Fact]
    public void ThrowIfFailure_OnSuccess_DoesNotThrow_AndReadsNothing()
    {
        Result.Ok().ThrowIfFailure(new { status = 1 });
        Result.Ok(5).ThrowIfFailure(new Dictionary<string, object?> { ["code"] = 1 });
        Result.Ok().ThrowIfFailure((IReadOnlyDictionary<string, object?>)new Dictionary<string, object?> { ["code"] = 1 });
    }

    [Theory]
    [MemberData(nameof(ReservedNames))]
    public void AReservedName_IsRejected_WhereTheExceptionIsMade(string name)
    {
        var extensions = new Dictionary<string, object?> { [name] = 1 };

        Assert.Throws<ArgumentException>(() => Result.Error(NotReady).ThrowIfFailure(extensions));
        Assert.Throws<ArgumentException>(() => Result.Error(NotReady).ToException().WithExtension(name, 1));
        Assert.Throws<ArgumentException>(() => new ResultException([ValidationMessage.Create(NotReady)], extensions));
        Assert.Contains(name, ResultException.ReservedExtensionNames, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void AnAnonymousObject_WithAReservedProperty_IsRejected()
    {
        var error = Assert.Throws<ArgumentException>(() => Result.Error(NotReady).ThrowIfFailure(new { detail = "x" }));

        Assert.Contains("'detail'", error.Message);
    }

    [Fact]
    public void ACollectionOrAString_IsRejected_AndNullIsRejected()
    {
        Assert.Throws<ArgumentException>(() => Result.Error(NotReady).ThrowIfFailure(new[] { 1, 2 }));
        Assert.Throws<ArgumentException>(() => Result.Error(NotReady).ThrowIfFailure("readiness"));
        Assert.Throws<ArgumentException>(() => Result.Error(NotReady).ThrowIfFailure(new Dictionary<string, int> { ["a"] = 1 }));
        Assert.Throws<ArgumentNullException>(() => Result.Error(NotReady).ThrowIfFailure((object?)null));
        Assert.Throws<ArgumentNullException>(() => Result.Error(NotReady).ThrowIfFailure((IReadOnlyDictionary<string, object?>)null!));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void AnEmptyName_IsRejected(string name)
        => Assert.Throws<ArgumentException>(() => Result.Error(NotReady).ToException().WithExtension(name, 1));

    [Fact]
    public void WithExtension_ReturnsANewException_AndLeavesTheOriginalUnchanged()
    {
        var original = Result.Error(NotReady).ToException();

        var extended = original.WithExtension("readiness", "starting").WithExtension("attempt", 1);

        Assert.Empty(original.Extensions);
        Assert.NotSame(original, extended);
        Assert.Equal(["readiness", "attempt"], extended.Extensions.Keys);
        Assert.Same(original.ValidationMessages, extended.ValidationMessages);
        Assert.Equal(original.Message, extended.Message);
    }

    [Fact]
    public void WithExtension_TheSameNameAgain_ReplacesTheValue()
    {
        var extended = Result.Error(NotReady).ToException().WithExtension("attempt", 1).WithExtension("attempt", 2);

        Assert.Equal(2, Assert.Single(extended.Extensions).Value);
    }

    [Fact]
    public void WithExtension_KeepsTheMessageOfEveryConstructor()
    {
        var fromKey = new ResultException(NotReady);

        Assert.Equal(fromKey.Message, fromKey.WithExtension("a", 1).Message);
        Assert.Equal("ValidationKey: Api.NotReady", fromKey.WithExtension("a", 1).Message);
    }

    [Fact]
    public void WithExtensions_MergesADictionary()
    {
        var extended = Result.Error(NotReady).ToException().WithExtension("a", 1)
            .WithExtensions(new Dictionary<string, object?> { ["a"] = 2, ["b"] = 3 });

        Assert.Equal(2, extended.Extensions["a"]);
        Assert.Equal(3, extended.Extensions["b"]);
    }

    [Fact]
    public void Extensions_CannotBeChangedThroughACast()
    {
        var extended = Result.Error(NotReady).ToException().WithExtension("a", 1);

        Assert.False(extended.Extensions is IDictionary<string, object?> { IsReadOnly: false });
    }

    [Fact]
    public void TheGenericOverload_KeepsTheAnonymousObjectsProperties_ForTheTrimmer()
    {
        var method = typeof(ResultExtensions).GetMethods()
            .Single(m => m.Name == nameof(ResultExtensions.ThrowIfFailure) && m.IsGenericMethodDefinition
                        && m.GetParameters()[0].ParameterType == typeof(ResultType));

        var annotation = method.GetGenericArguments()[0].GetCustomAttribute<DynamicallyAccessedMembersAttribute>();
        Assert.NotNull(annotation);
        Assert.Equal(DynamicallyAccessedMemberTypes.PublicProperties, annotation.MemberTypes);
        Assert.Null(method.GetCustomAttribute<RequiresUnreferencedCodeAttribute>());
    }
}
