using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using JV.ResultUtilities;
using JV.ResultUtilities.Exceptions;
using JV.ResultUtilities.Extensions;
using JV.ResultUtilities.ValidationMessage;

namespace ResultTests;

/// <summary>
/// Issue #47: <see cref="ResultType.Keys"/> on every result, and <c>ToException()</c> / <c>Throw()</c> so a
/// failure can end a method without a dead statement after it.
/// </summary>
public class ResultKeysAndThrowTests
{
    private static readonly ValidationKeyDefinition Timeout = ValidationKeyDefinition.Create("Sync.Timeout");
    private static readonly ValidationKeyDefinition Conflict = ValidationKeyDefinition.Create("Sync.Conflict");

    private static Result Failure() =>
        Result.Create([ValidationMessage.Create(Timeout), ValidationMessage.Create(Conflict)]);

    [Fact]
    public void Keys_ListsTranslationKeysInOrder()
    {
        Assert.Equal(["Sync.Timeout", "Sync.Conflict"], Failure().Keys);
        Assert.Equal(["Sync.Timeout"], Result.Error<int>(Timeout).Keys);
    }

    [Fact]
    public void Keys_IsEmptyOnSuccess()
    {
        Assert.Empty(Result.Ok().Keys);
        Assert.Empty(Result.Ok(1).Keys);
    }

    [Fact]
    public void Keys_IsTheTranslationKey_LikeResultExceptionKeys()
    {
        var key = ValidationKeyDefinition.Create("Sync.Timeout", "errors.sync.timeout");
        var result = Result.Error(key);

        Assert.Equal(["errors.sync.timeout"], result.Keys);
        Assert.Equal(result.Keys, new ResultException(result).Keys);
    }

    // Structured loggers (Microsoft.Extensions.Logging, Serilog) render an IEnumerable placeholder value as a
    // list rather than calling ToString(); the test project has no logging package, so pin the value's type.
    [Fact]
    public void Keys_IsAReadOnlyListOfString_ForAStructuredKeysPlaceholder()
    {
        Assert.Equal(typeof(IReadOnlyList<string>), typeof(ResultType).GetProperty(nameof(ResultType.Keys))!.PropertyType);

        object placeholderValue = Failure().Keys;

        var keys = Assert.IsAssignableFrom<IReadOnlyList<string>>(placeholderValue);
        Assert.Equal(["Sync.Timeout", "Sync.Conflict"], keys);
    }

    [Fact]
    public void ToException_CarriesTheFailuresMessages()
    {
        var failure = Failure();

        var exception = failure.ToException();

        Assert.Equal(failure.ValidationMessages, exception.ValidationMessages);
        Assert.Equal(failure.Keys, exception.Keys);
        Assert.Equal(new ResultException(failure).Message, exception.Message);
    }

    [Fact]
    public void ToException_AsTheLastStatementOfANonVoidMethod_Throws()
    {
        var exception = Assert.Throws<ResultException>(() => LoadOrThrow(Result.Error<string>(Timeout)));

        Assert.Equal(["Sync.Timeout"], exception.Keys);
        Assert.Equal("loaded", LoadOrThrow(Result.Ok("loaded")));
    }

    // Compiling at all is the assertion: no return or UnreachableException after the throw (CS0161 otherwise).
    private static string LoadOrThrow(Result<string> result)
    {
        if (result.IsSuccessful) return result.Value;
        throw result.ToException();
    }

    [Fact]
    public void ToException_OnSuccess_ThrowsInvalidOperationException()
    {
        Assert.Throws<InvalidOperationException>(() => Result.Ok().ToException());
        Assert.Throws<InvalidOperationException>(() => Result.Ok(1).ToException());
    }

    [Fact]
    public void ToException_OnNull_ThrowsArgumentNullException()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => ((ResultType)null!).ToException());
        Assert.Equal("failure", exception.ParamName);
    }

    [Fact]
    public void Throw_ThrowsTheResultException()
    {
        var exception = Assert.Throws<ResultException>(() => Failure().Throw());

        Assert.Equal(["Sync.Timeout", "Sync.Conflict"], exception.Keys);
    }

    [Fact]
    public void Throw_OnSuccess_ThrowsInvalidOperationException()
    {
        Assert.Throws<InvalidOperationException>(() => Result.Ok().Throw());
        Assert.Throws<InvalidOperationException>(() => Result.Ok(1).Throw());
    }

    [Fact]
    public void Throw_EndsNullableFlow()
    {
        Assert.Throws<ResultException>(() => NameLength(null, Failure()));
        Assert.Equal(3, NameLength("abc", Failure()));
    }

    // Compiling under TreatWarningsAsErrors is the assertion: without [DoesNotReturn] on Throw(),
    // 'name.Length' warns CS8602 (possible null dereference).
    private static int NameLength(string? name, ResultType failure)
    {
        if (name is null) failure.Throw();
        return name.Length;
    }

    [Fact]
    public void Throw_IsMarkedDoesNotReturn_InItsStaticForm()
    {
        var throwMethod = typeof(ResultExtensions).GetMethod(nameof(ResultExtensions.Throw), [typeof(ResultType)])!;

        Assert.True(throwMethod.IsDefined(typeof(DoesNotReturnAttribute)));
    }
}
