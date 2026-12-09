using System.Text.Json;
using JV.ResultUtilities;
using JV.ResultUtilities.Extensions;
using JV.ResultUtilities.ValidationMessage;

namespace ResultTests;

/// <summary>
/// Issue #58: a serialized failed result never writes the value of a parameter its key marks sensitive, with
/// reflection-based and source-generated JSON, while the message's properties keep the real value in code.
/// A key that marks nothing serializes as <see cref="ResultJsonSerializationTests"/> pins it.
/// </summary>
public class SensitiveParameterJsonTests
{
    private const string Secret = "https://admin:s3cr3t@feeds.example.com/rss";
    private const string SecretEmail = "ada@example.com";

    private static readonly ValidationKeyDefinition Unreachable = ValidationKeyDefinition
        .Create("Feed.Unreachable")
        .WithUriParameter("url")
        .WithIntParameter("attempts")
        .WithSensitiveParameter("url");

    private static readonly ValidationKeyDefinition BadEmail = ValidationKeyDefinition
        .Create("User.BadEmail")
        .WithStringParameter("email")
        .WithFieldParameter("email")
        .WithSensitiveParameter("email");

    private static readonly ValidationKeyDefinition TokenRejected = ValidationKeyDefinition
        .Create("Auth.TokenRejected")
        .WithSensitiveParameters()
        .WithStringParameter("token");

    public static TheoryData<string> Modes => ["reflection", "source-generated"];

    private static JsonSerializerOptions Options(string mode, JsonSerializerDefaults defaults = JsonSerializerDefaults.General) =>
        mode == "reflection"
            ? new JsonSerializerOptions(defaults)
            : new JsonSerializerOptions(defaults) { TypeInfoResolver = ResultJsonContext.Default };

    [Theory]
    [MemberData(nameof(Modes))]
    public void PositionalParameters_SerializeRedacted(string mode)
    {
        var json = JsonSerializer.Serialize(Result.Error(Unreachable, [new Uri(Secret), 3]), Options(mode));

        Assert.Equal(
            """{"IsSuccessful":false,"IsFailure":true,"ValidationMessages":[{"TranslationKey":"Feed.Unreachable","Parameters":["***","3"],"KeyDefinition":{"Key":"Feed.Unreachable","TranslationKey":"Feed.Unreachable","Parameters":[{"Name":"url","Type":9,"DefaultValue":null,"IsSensitive":true},{"Name":"attempts","Type":1,"DefaultValue":null,"IsSensitive":false}],"FieldName":null,"Metadata":{},"FieldParameter":null},"RawParameters":["***",3],"NamedParameters":{"url":"***","attempts":3},"Field":null}],"Keys":["Feed.Unreachable"]}""",
            json);
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public void AnObjectAsTheParameters_SerializesRawParametersByPosition(string mode)
    {
        var json = JsonSerializer.Serialize(Result.Error<JsonUser>(Unreachable, new { url = new Uri(Secret), attempts = 3 }), Options(mode));

        Assert.DoesNotContain("s3cr3t", json);
        Assert.Contains("""
                        "RawParameters":["***",3],"NamedParameters":{"url":"***","attempts":3}
                        """, json);
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public void ASensitiveFieldParameter_SerializesTheFieldRedacted(string mode)
    {
        var json = JsonSerializer.Serialize(Result.Error(BadEmail, [SecretEmail]), Options(mode));

        Assert.DoesNotContain(SecretEmail, json);
        Assert.EndsWith(""","Field":"***"}],"Keys":["User.BadEmail"]}""", json);
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public void AFieldFromAtField_SerializesAsGiven(string mode)
    {
        var message = ValidationMessage.Create(BadEmail, SecretEmail).AtField("/users/0/email");
        var json = JsonSerializer.Serialize(Result.Error([message]), Options(mode));

        Assert.DoesNotContain(SecretEmail, json);
        Assert.Contains(""","Field":"/users/0/email"}""", json);
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public void ALenientMessage_SerializesEverySensitiveValueRedacted_IncludingSurplusOnes(string mode)
    {
        var message = ValidationMessage.CreateLenient(TokenRejected, "tok-1", "tok-2");
        var json = JsonSerializer.Serialize(Result.Error([message]), Options(mode));

        Assert.DoesNotContain("tok-", json);
        Assert.Contains("""
                        "Parameters":["***","***"],
                        """, json);
        Assert.Contains("""
                        "RawParameters":["***","***"],"NamedParameters":{"token":"***","1":"***"}
                        """, json);
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public void ALenientMessageWithoutParameters_SerializesNullRawParameters(string mode)
    {
        var json = JsonSerializer.Serialize(Result.Error([ValidationMessage.CreateLenient(TokenRejected, (object?[]?)null)]), Options(mode));

        Assert.Contains("""
                        "RawParameters":null,
                        """, json);
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public void WebDefaults_RedactUnderTheCamelCaseNames(string mode)
    {
        var json = JsonSerializer.Serialize(Result.Error(BadEmail, [SecretEmail]), Options(mode, JsonSerializerDefaults.Web));

        Assert.DoesNotContain(SecretEmail, json);
        Assert.Contains("""
                        "parameters":["***"],
                        """, json);
        Assert.Contains("""
                        "rawParameters":["***"],"namedParameters":{"email":"***"},"field":"***"}
                        """, json);
    }

    [Fact]
    public void TheRedactedMembers_AreNotSerialized()
    {
        var json = JsonSerializer.Serialize(Result.Error(Unreachable, [new Uri(Secret), 3]));

        Assert.DoesNotContain("Redacted", json);
    }

    [Fact]
    public void SerializingAMessage_LeavesItsPropertiesWithTheRealValues()
    {
        var result = Result.Error(BadEmail, [SecretEmail]);
        JsonSerializer.Serialize(result);
        var message = result.ValidationMessages.Single();

        Assert.Equal([SecretEmail], message.Parameters);
        Assert.Equal([SecretEmail], message.RawParameters!);
        Assert.Equal(SecretEmail, message.NamedParameters["email"]);
        Assert.Equal(SecretEmail, message.Field);
        Assert.Equal(["***"], message.RedactedParameters);
        Assert.Equal("***", message.RedactedField);
    }
}
