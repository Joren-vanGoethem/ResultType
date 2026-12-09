using System.Net;
using System.Reflection;
using JV.ResultUtilities;
using JV.ResultUtilities.Extensions;
using JV.ResultUtilities.ValidationMessage;

namespace ResultTests;

/// <summary>
/// Issue #44: a message carries the field it failed on, known at runtime, through <c>WithFieldParameter</c> on the
/// key or <c>AtField</c> on the message or result. <see cref="ValidationMessage.Field"/> resolves it: per-message
/// field, then the field parameter's value, then the key's static <c>FieldName</c>.
/// </summary>
public class PerMessageFieldTests
{
    private static readonly ValidationKeyDefinition TagInvalid = ValidationKeyDefinition
        .Create("Tag.Invalid")
        .WithStringParameter("path")
        .WithStringParameter("value")
        .WithFieldParameter("path");

    private static readonly ValidationKeyDefinition EmailInvalid = ValidationKeyDefinition
        .Create("User.EmailInvalid").WithStringParameter("email").WithFieldName("email");

    private static readonly MethodInfo[] ParameterBuilders = typeof(TranslationKeyBuilderExtensions)
        .GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
        .Where(m => !m.IsGenericMethodDefinition // WithEnumParameter<TEnum> takes a type argument; EnumLikeParameterTests covers it
                    && m.Name.StartsWith("With", StringComparison.Ordinal) && m.Name.EndsWith("Parameter", StringComparison.Ordinal))
        .ToArray();

    public static TheoryData<string> Builders => new(ParameterBuilders.Select(m => m.Name));

    private static ValidationKeyDefinition Build(ValidationKeyDefinition key, string builder, string name) =>
        (ValidationKeyDefinition)ParameterBuilders.Single(m => m.Name == builder).Invoke(null, [key, name, null])!;

    private sealed class CustomMessage(ValidationKeyDefinition key, object?[] parameters) : ValidationMessage(key, parameters)
    {
        public string Extra { get; } = "kept";
    }

    // --- resolution and precedence ---

    [Fact]
    public void KeyWithoutField_HasNoField()
    {
        var message = ValidationMessage.Create(ValidationKeyDefinition.Create("Legacy.Locked"));

        Assert.Null(message.Field);
        Assert.Null(message.RedactedField);
    }

    [Fact]
    public void StaticFieldName_IsTheField()
    {
        var message = ValidationMessage.Create(EmailInvalid, "a@");

        Assert.Equal("email", message.Field);
        Assert.Equal("email", message.RedactedField);
    }

    [Fact]
    public void FieldParameter_GivesEachMessageItsRuntimeField()
    {
        var first = ValidationMessage.Create(TagInvalid, "tags[2]", "x");
        var second = ValidationMessage.Create(TagInvalid, "tags[5]", "y");

        Assert.Equal("tags[2]", first.Field);
        Assert.Equal("tags[5]", second.Field);
        Assert.Equal("path", TagInvalid.FieldParameter);
    }

    [Fact]
    public void FieldParameter_WinsOverFieldName()
    {
        var key = TagInvalid.WithFieldName("tags");

        Assert.Equal("tags[2]", ValidationMessage.Create(key, "tags[2]", "x").Field);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void BlankFieldParameterValue_FallsBackToFieldName(string blank)
    {
        var key = TagInvalid.WithFieldName("tags");

        Assert.Equal("tags", ValidationMessage.Create(key, blank, "x").Field);
        Assert.Null(ValidationMessage.Create(TagInvalid, blank, "x").Field);
    }

    [Fact]
    public void AtField_WinsOverFieldParameterAndFieldName()
    {
        var key = TagInvalid.WithFieldName("tags");

        var message = ValidationMessage.Create(key, "tags[2]", "x").AtField("/tags/7");

        Assert.Equal("/tags/7", message.Field);
        Assert.Equal("/tags/7", message.RedactedField);
    }

    [Fact]
    public void FieldParameter_UsesTheInvariantFormattedValue()
    {
        var key = ValidationKeyDefinition.Create("Step.Invalid").WithIntParameter("index").WithFieldParameter("index");

        Assert.Equal("3", ValidationMessage.Create(key, 3).Field);
    }

    [Fact]
    public void LenientMessage_ReadsTheFieldParameterByPosition_AndFallsBackWhenMissing()
    {
        var key = TagInvalid.WithFieldName("tags");

        Assert.Equal("tags[1]", ValidationMessage.CreateLenient(key, "tags[1]").Field);
        Assert.Equal("tags", ValidationMessage.CreateLenient(key).Field);
    }

    [Fact]
    public void HandSetMetadataNamingAnUndeclaredParameter_FallsBackToFieldName()
    {
        var key = EmailInvalid.WithMetadata(ValidationKeyMetadata.FieldParameter, "nope");

        Assert.Equal("nope", key.FieldParameter);
        Assert.Equal("email", ValidationMessage.Create(key, "a@").Field);
    }

    // --- WithFieldParameter ---

    [Fact]
    public void WithFieldParameter_StoresWellKnownMetadata()
    {
        Assert.Equal("field.parameter", ValidationKeyMetadata.FieldParameter);
        Assert.True(TagInvalid.TryGetMetadata<string>(ValidationKeyMetadata.FieldParameter, out var name));
        Assert.Equal("path", name);
        Assert.Null(EmailInvalid.FieldParameter);
    }

    [Fact]
    public void WithFieldParameter_UnknownName_Throws()
    {
        var error = Assert.Throws<ArgumentException>(() => EmailInvalid.WithFieldParameter("path"));

        Assert.Equal("name", error.ParamName);
        Assert.StartsWith("Key 'User.EmailInvalid' declares no parameter named 'path'. Declare the parameter before marking it as the field.", error.Message);
        Assert.Throws<ArgumentException>(() => EmailInvalid.WithFieldParameter(" "));
        Assert.Throws<ArgumentException>(() => EmailInvalid.WithFieldParameter(null!));
    }

    [Fact]
    public void WithFieldParameter_ReturnsACopy_AndAgainReplacesTheName()
    {
        var plain = ValidationKeyDefinition.Create("Tag.Invalid").WithStringParameter("path").WithStringParameter("value");

        var marked = plain.WithFieldParameter("path").WithFieldParameter("value");

        Assert.Null(plain.FieldParameter);
        Assert.Equal("value", marked.FieldParameter);
        Assert.Equal("x", ValidationMessage.Create(marked, "tags[2]", "x").Field);
    }

    [Fact]
    public void FieldParameter_SurvivesLaterKeyModifiers()
    {
        var key = TagInvalid
            .WithFieldName("tags")
            .WithMetadata("severity", "warning")
            .WithHttpStatusCode(HttpStatusCode.UnprocessableEntity)
            .WithHttpStatusPriority(5)
            .WithSensitiveParameter("value")
            .WithSensitiveParameters();

        Assert.Equal("path", key.FieldParameter);
        Assert.Equal("tags", key.FieldName);
    }

    [Theory]
    [MemberData(nameof(Builders))]
    public void FieldParameter_SurvivesEveryLaterParameterBuilder(string builder)
    {
        var key = Build(TagInvalid, builder, "later");

        Assert.Equal("path", key.FieldParameter);
        Assert.Equal(3, key.Parameters.Count);
    }

    // --- sensitive field parameter ---

    [Fact]
    public void SensitiveFieldParameter_IsRedactedInRedactedField_Only()
    {
        var key = TagInvalid.WithSensitiveParameter("path");

        var message = ValidationMessage.Create(key, "tags[2]", "x");

        Assert.Equal("tags[2]", message.Field);
        Assert.Equal(ValidationParameter.RedactedValue, message.RedactedField);
    }

    [Fact]
    public void SensitiveMark_AppliesWhicheverIsCalledFirst()
    {
        var markFirst = ValidationKeyDefinition.Create("Tag.Invalid").WithStringParameter("path")
            .WithSensitiveParameter("path").WithFieldParameter("path");
        var allSensitive = ValidationKeyDefinition.Create("Tag.Invalid").WithSensitiveParameters()
            .WithStringParameter("path").WithFieldParameter("path");

        Assert.Equal("***", ValidationMessage.Create(markFirst, "tags[2]").RedactedField);
        Assert.Equal("***", ValidationMessage.Create(allSensitive, "tags[2]").RedactedField);
    }

    [Fact]
    public void AtField_IsNotRedacted_EvenOnASensitiveFieldParameter()
    {
        var key = TagInvalid.WithSensitiveParameter("path");

        Assert.Equal("tags[2]", ValidationMessage.Create(key, "secret", "x").AtField("tags[2]").RedactedField);
    }

    // --- ValidationMessage.AtField ---

    [Fact]
    public void AtField_ReturnsACopy_KeepingKeyAndParameters()
    {
        var original = ValidationMessage.Create(EmailInvalid, "a@");

        var copy = original.AtField("contacts[3].email");

        Assert.NotSame(original, copy);
        Assert.Equal("email", original.Field);
        Assert.Equal("contacts[3].email", copy.Field);
        Assert.Same(original.KeyDefinition, copy.KeyDefinition);
        Assert.Equal(original.Parameters, copy.Parameters);
        Assert.Equal(original.NamedParameters, copy.NamedParameters);
        Assert.Equal(original.MapToErrorMessage(), copy.MapToErrorMessage());
    }

    [Fact]
    public void AtField_KeepsTheSubclass()
    {
        var copy = new CustomMessage(EmailInvalid, ["a@"]).AtField("x");

        var custom = Assert.IsType<CustomMessage>(copy);
        Assert.Equal("kept", custom.Extra);
        Assert.Equal("x", custom.Field);
    }

    [Fact]
    public void AtField_Again_ReplacesTheField()
    {
        Assert.Equal("b", ValidationMessage.Create(EmailInvalid, "a@").AtField("a").AtField("b").Field);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void AtField_Blank_Throws(string? field)
    {
        var message = ValidationMessage.Create(EmailInvalid, "a@");

        Assert.Equal("field", Assert.Throws<ArgumentException>(() => message.AtField(field!)).ParamName);
    }

    // --- Result.AtField / Result<T>.AtField ---

    [Fact]
    public void ResultAtField_SetsTheFieldOnEveryMessage_ReplacingTheirOwn()
    {
        var failure = Result.Create([
            ValidationMessage.Create(EmailInvalid, "a@"),
            ValidationMessage.Create(TagInvalid, "tags[2]", "x"),
            ValidationMessage.Create(ValidationKeyDefinition.Create("Legacy.Locked")).AtField("old"),
        ]);

        var moved = failure.AtField("items[4]");

        Assert.Equal(["items[4]", "items[4]", "items[4]"], moved.ValidationMessages.Select(m => m.Field));
        Assert.Equal(failure.Keys, moved.Keys);
        Assert.Equal("email", failure.ValidationMessages[0].Field);
    }

    [Fact]
    public void ResultAtField_OnError_ReadsLikeTheIssue()
    {
        var failure = Result.Error(EmailInvalid, "a@").AtField("tags[2]");

        Assert.Equal("tags[2]", Assert.Single(failure.ValidationMessages).Field);
    }

    [Fact]
    public void TypedResultAtField_KeepsTheTypeAndTheFailure()
    {
        Result<int> failure = Result<int>.Error(EmailInvalid, "a@").AtField("contacts[0].email");

        Assert.True(failure.IsFailure);
        Assert.Equal("contacts[0].email", Assert.Single(failure.ValidationMessages).Field);
    }

    [Fact]
    public void AtField_OnSuccess_ReturnsTheSameResult()
    {
        var ok = Result.Ok();
        var typed = Result.Ok(5);

        Assert.Same(ok, ok.AtField("x"));
        Assert.Same(typed, typed.AtField("x"));
    }

    [Fact]
    public void ResultAtField_Blank_Throws_EvenOnSuccess()
    {
        Assert.Throws<ArgumentException>(() => Result.Ok().AtField(" "));
        Assert.Throws<ArgumentException>(() => Result.Ok(1).AtField(""));
        Assert.Throws<ArgumentNullException>(() => ((Result)null!).AtField("x"));
    }

    [Fact]
    public void ResultAtField_StaticForm()
    {
        var failure = ResultFieldExtensions.AtField(Result.Error(EmailInvalid, "a@"), "x");
        var typed = ResultFieldExtensions.AtField(Result<int>.Error(EmailInvalid, "a@"), "y");

        Assert.Equal("x", failure.ValidationMessages[0].Field);
        Assert.Equal("y", typed.ValidationMessages[0].Field);
    }

    // --- FieldPath ---

    [Theory]
    [InlineData("tags[2]", "/tags/2")]
    [InlineData("references[0].url", "/references/0/url")]
    [InlineData("email", "/email")]
    [InlineData("a[0][1]", "/a/0/1")]
    [InlineData("[0].name", "/0/name")]
    [InlineData("map[a.b].c", "/map/a.b/c")]
    [InlineData("a/b", "/a~1b")]
    [InlineData("a~b", "/a~0b")]
    [InlineData("a~1", "/a~01")]
    [InlineData("a[unclosed", "/a/unclosed")]
    [InlineData("a..b", "/a//b")]
    [InlineData("", "")]
    [InlineData("/steps/3/target", "/steps/3/target")]
    [InlineData("/already~1escaped", "/already~1escaped")]
    public void ToJsonPointer(string field, string pointer)
    {
        Assert.Equal(pointer, FieldPath.ToJsonPointer(field));
    }

    [Theory]
    [InlineData("/tags/2", "tags[2]")]
    [InlineData("/references/0/url", "references[0].url")]
    [InlineData("/email", "email")]
    [InlineData("/0/name", "[0].name")]
    [InlineData("/map/a.b/c", "map[a.b].c")]
    [InlineData("/a~1b", "[a/b]")]
    [InlineData("/a~0b", "a~b")]
    [InlineData("/a~01", "a~1")]
    [InlineData("/a//b", "a[].b")]
    [InlineData("/", "[]")]
    [InlineData("", "")]
    [InlineData("tags[2]", "tags[2]")]
    public void ToName(string pointer, string name)
    {
        Assert.Equal(name, FieldPath.ToName(pointer));
    }

    [Theory]
    [InlineData("/tags/2")]
    [InlineData("/references/0/url")]
    [InlineData("/a~1b/c~0d")]
    [InlineData("/a//b")]
    [InlineData("//a")]
    [InlineData("/")]
    [InlineData("/map/a.b/[x")]
    [InlineData("/~1x")]
    public void Pointer_RoundTripsThroughName(string pointer)
    {
        Assert.Equal(pointer, FieldPath.ToJsonPointer(FieldPath.ToName(pointer)));
    }

    [Fact]
    public void FieldPath_Null_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => FieldPath.ToJsonPointer(null!));
        Assert.Throws<ArgumentNullException>(() => FieldPath.ToName(null!));
    }
}
