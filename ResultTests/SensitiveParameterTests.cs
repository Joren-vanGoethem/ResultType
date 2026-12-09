using System.Net;
using System.Reflection;
using JV.ResultUtilities;
using JV.ResultUtilities.Exceptions;
using JV.ResultUtilities.Extensions;
using JV.ResultUtilities.ValidationMessage;

namespace ResultTests;

/// <summary>
/// Issue #45: a parameter a key marks sensitive never shows its value in exception text,
/// <c>ToString()</c>, <c>ToStringWithParameters()</c> or <c>MapToErrorMessage()</c>, while a translator still
/// receives the real value. Keys that mark nothing render exactly as before.
/// </summary>
public class SensitiveParameterTests
{
    private const string Secret = "https://admin:s3cr3t@feeds.example.com/rss";

    private static readonly ValidationKeyDefinition Unreachable = ValidationKeyDefinition
        .Create("Feed.Unreachable")
        .WithUriParameter("url")
        .WithIntParameter("attempts")
        .WithSensitiveParameter("url");

    private static readonly ValidationKeyDefinition Plain = ValidationKeyDefinition
        .Create("Feed.Unreachable")
        .WithUriParameter("url")
        .WithIntParameter("attempts");

    private static readonly MethodInfo[] ParameterBuilders = typeof(TranslationKeyBuilderExtensions)
        .GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
        .Where(m => !m.IsGenericMethodDefinition // WithEnumParameter<TEnum> takes a type argument; EnumLikeParameterTests covers it
                    && m.Name.StartsWith("With", StringComparison.Ordinal) && m.Name.EndsWith("Parameter", StringComparison.Ordinal))
        .ToArray();

    public static TheoryData<string> Builders => new(ParameterBuilders.Select(m => m.Name));

    private static ValidationKeyDefinition Build(ValidationKeyDefinition key, string builder, string name) =>
        (ValidationKeyDefinition)ParameterBuilders.Single(m => m.Name == builder).Invoke(null, [key, name, null])!;

    private static ValidationMessage Message() => ValidationMessage.Create(Unreachable, new Uri(Secret), 3);

    [Fact]
    public void RedactedValue_IsTheOneMarker()
    {
        Assert.Equal("***", ValidationParameter.RedactedValue);
    }

    [Fact]
    public void MapToErrorMessage_RedactsOnlyTheSensitiveValue()
    {
        Assert.Equal("ValidationKey: Feed.Unreachable Parameters: ***, 3", Message().MapToErrorMessage());
    }

    [Fact]
    public void ResultException_MessageAndToString_NeverShowTheValue()
    {
        var single = new ResultException(Message());
        var fromResult = new ResultException(Result.Error(Unreachable, new object[] { new Uri(Secret), 3 }));
        var fromArray = new ResultException([Message(), Message()]);
        var fromList = new ResultException((IList<ValidationMessage>)[Message()]);
        var fromSequence = new ResultException(Enumerable.Repeat(Message(), 1));

        foreach (var exception in new[] { single, fromResult, fromArray, fromList, fromSequence })
        {
            Assert.DoesNotContain("s3cr3t", exception.Message);
            Assert.DoesNotContain("s3cr3t", exception.ToString());
            Assert.Contains("Parameters: ***, 3", exception.Message);
        }
    }

    [Fact]
    public void Result_ToStringAndToStringWithParameters_NeverShowTheValue()
    {
        var failure = Result<int>.Error(Unreachable, new object[] { new Uri(Secret), 3 });

        Assert.Equal("Feed.Unreachable", failure.ToString());
        Assert.Equal("ValidationKey: Feed.Unreachable Parameters: ***, 3", failure.ToStringWithParameters());
        Assert.DoesNotContain("s3cr3t", failure.ValidationMessages[0].ToString());
    }

    [Fact]
    public void TranslatorInput_KeepsTheRealValue()
    {
        var message = Message();

        Assert.Equal([Secret, "3"], message.Parameters);
        Assert.Equal(new Uri(Secret), message.NamedParameters["url"]);
        Assert.Equal(["***", "3"], message.RedactedParameters);
        Assert.Equal("***", message.RedactedNamedParameters["url"]);
        Assert.Equal(3, message.RedactedNamedParameters["attempts"]);
    }

    [Fact]
    public void WithSensitiveParameters_MarksEveryParameter_IncludingLaterOnes()
    {
        var key = ValidationKeyDefinition.Create("Auth.TokenRejected")
            .WithStringParameter("token")
            .WithSensitiveParameters()
            .WithStringParameter("issuer");

        var message = ValidationMessage.Create(key, "abc.def", "idp");

        Assert.All(key.Parameters, p => Assert.True(p.IsSensitive));
        Assert.Equal("ValidationKey: Auth.TokenRejected Parameters: ***, ***", message.MapToErrorMessage());
        Assert.Equal(["abc.def", "idp"], message.Parameters);
    }

    [Fact]
    public void WithSensitiveParameters_RedactsSurplusLenientValues()
    {
        var key = ValidationKeyDefinition.Create("External.Rejected").WithStringParameter("code").WithSensitiveParameters();

        var message = ValidationMessage.CreateLenient(key, "E1", "raw detail");

        Assert.Equal(["***", "***"], message.RedactedParameters);
        Assert.Equal("***", message.RedactedNamedParameters["1"]);
        Assert.Equal("raw detail", message.NamedParameters["1"]);
    }

    [Fact]
    public void WithSensitiveParameter_LeavesSurplusLenientValuesVisible()
    {
        var message = ValidationMessage.CreateLenient(Unreachable, Secret, 3, "extra");

        Assert.Equal("ValidationKey: Feed.Unreachable Parameters: ***, 3, extra", message.MapToErrorMessage());
    }

    [Fact]
    public void WithSensitiveParameter_UnknownName_Throws()
    {
        var error = Assert.Throws<ArgumentException>(() => Plain.WithSensitiveParameter("uri"));

        Assert.Equal("name", error.ParamName);
        Assert.StartsWith("Key 'Feed.Unreachable' declares no parameter named 'uri'.", error.Message);
        Assert.Throws<ArgumentException>(() => Plain.WithSensitiveParameter(" "));
    }

    [Fact]
    public void WithSensitiveParameter_ReturnsACopy()
    {
        _ = Plain.WithSensitiveParameter("url");

        Assert.All(Plain.Parameters, p => Assert.False(p.IsSensitive));
    }

    [Fact]
    public void ValidationParameter_Constructor_TakesTheFlag()
    {
        var key = ValidationKeyDefinition.Create("Feed.Unreachable", new ValidationParameter("url", ParameterType.Uri, null, isSensitive: true));

        Assert.False(new ValidationParameter("url", ParameterType.Uri).IsSensitive);
        Assert.Equal("ValidationKey: Feed.Unreachable Parameters: ***", ValidationMessage.Create(key, new Uri(Secret)).MapToErrorMessage());
    }

    [Fact]
    public void TheMark_SurvivesLaterKeyModifiers()
    {
        var key = Unreachable
            .WithFieldName("feedUrl")
            .WithMetadata("severity", "warning")
            .WithHttpStatusCode(HttpStatusCode.BadGateway)
            .WithHttpStatusPriority(5);

        Assert.True(key.Parameters[0].IsSensitive);
        Assert.False(key.Parameters[1].IsSensitive);
    }

    [Theory]
    [MemberData(nameof(Builders))]
    public void TheMark_SurvivesEveryLaterParameterBuilder(string builder)
    {
        var key = Build(Unreachable, builder, "later");

        Assert.Equal([true, false, false], key.Parameters.Select(p => p.IsSensitive));
    }

    [Theory]
    [MemberData(nameof(Builders))]
    public void WithSensitiveParameters_BeforeOrAfterABuilder_GivesTheSameKey(string builder)
    {
        var bare = ValidationKeyDefinition.Create("Key.Name").WithFieldName("email");

        var markFirst = Build(bare.WithSensitiveParameters(), builder, "value");
        var markLast = Build(bare, builder, "value").WithSensitiveParameters();

        Assert.Equal(markLast.Parameters.Select(p => (p.Name, p.Type, p.IsSensitive)), markFirst.Parameters.Select(p => (p.Name, p.Type, p.IsSensitive)));
        Assert.True(markFirst.Parameters.Single().IsSensitive);
        Assert.Equal("email", markFirst.FieldName);
    }

    [Fact]
    public void UnmarkedKey_RendersExactlyAsBefore()
    {
        var message = ValidationMessage.Create(Plain, new Uri(Secret), 3);
        var bare = ValidationMessage.Create(ValidationKeyDefinition.Create("Feed.Missing"));

        Assert.Equal($"ValidationKey: Feed.Unreachable Parameters: {Secret}, 3", message.MapToErrorMessage());
        Assert.Equal("ValidationKey: Feed.Missing", bare.MapToErrorMessage());
        Assert.Equal($"ValidationKey: Feed.Unreachable Parameters: {Secret}, 3; ValidationKey: Feed.Missing",
            new ResultException([message, bare]).Message);
        Assert.Same(message.Parameters, message.RedactedParameters);
        Assert.Same(message.NamedParameters, message.RedactedNamedParameters);
        Assert.All(Plain.Parameters, p => Assert.False(p.IsSensitive));
    }

    [Fact]
    public void RedactedText_KeepsBraceEscaping()
    {
        var key = ValidationKeyDefinition.Create("Template.Bad").WithStringParameter("template").WithStringParameter("secret")
            .WithSensitiveParameter("secret");

        Assert.Equal("ValidationKey: Template.Bad Parameters: {{0}}, ***", ValidationMessage.Create(key, "{0}", "x").MapToErrorMessage());
    }
}
