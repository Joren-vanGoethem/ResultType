using System.Text.Json;
using System.Text.Json.Serialization;
using JV.ResultUtilities;
using JV.ResultUtilities.ValidationMessage;

namespace ResultTests;

public sealed record JsonUser(string Name);

/// <summary>The source-generated path: the generator reads the contract at compile time, not by reflection.</summary>
[JsonSerializable(typeof(Result<int>))]
[JsonSerializable(typeof(Result<string>))]
[JsonSerializable(typeof(Result<JsonUser>))]
[JsonSerializable(typeof(Result))]
[JsonSerializable(typeof(int))]
internal sealed partial class ResultJsonContext : JsonSerializerContext;

/// <summary>
/// Issue #55: a failed <see cref="Result{TValue}"/> threw <see cref="InvalidOperationException"/> from
/// <c>Value</c> when serialized. Every string pinned below is what the library wrote before the fix, except the
/// failed <c>Result&lt;T&gt;</c> rows, which it could not write at all. Issue #58 then dropped the
/// <c>Redacted…</c> message members from the JSON; <see cref="SensitiveParameterJsonTests"/> covers keys that mark
/// a parameter sensitive.
/// </summary>
public class ResultJsonSerializationTests
{
    private static readonly ValidationKeyDefinition NotFound = ValidationKeyDefinition.Create("User.NotFound");

    private static readonly ValidationKeyDefinition Missing = ValidationKeyDefinition.Create("User.Missing",
        new ValidationParameter("Id", ParameterType.Integer));

    private const string NotFoundMessages =
        ""","ValidationMessages":[{"TranslationKey":"User.NotFound","Parameters":[],"KeyDefinition":{"Key":"User.NotFound","TranslationKey":"User.NotFound","Parameters":[],"FieldName":null,"Metadata":{},"FieldParameter":null},"RawParameters":[],"NamedParameters":{},"Field":null}],"Keys":["User.NotFound"]""";

    private const string MissingMessages =
        ""","ValidationMessages":[{"TranslationKey":"User.Missing","Parameters":["7"],"KeyDefinition":{"Key":"User.Missing","TranslationKey":"User.Missing","Parameters":[{"Name":"Id","Type":1,"DefaultValue":null,"IsSensitive":false}],"FieldName":null,"Metadata":{},"FieldParameter":null},"RawParameters":[7],"NamedParameters":{"Id":7},"Field":null}],"Keys":["User.Missing"]""";

    private const string FailedResult = """{"IsSuccessful":false,"IsFailure":true""" + NotFoundMessages + "}";

    public static TheoryData<string> Modes => ["reflection", "source-generated"];

    private static JsonSerializerOptions Options(string mode, JsonSerializerDefaults defaults = JsonSerializerDefaults.General) =>
        mode == "reflection"
            ? new JsonSerializerOptions(defaults)
            : new JsonSerializerOptions(defaults) { TypeInfoResolver = ResultJsonContext.Default };

    [Theory]
    [MemberData(nameof(Modes))]
    public void SuccessfulResultOfT_SerializesUnchanged(string mode)
    {
        var options = Options(mode);

        Assert.Equal("""{"Value":42,"IsSuccessful":true,"IsFailure":false,"ValidationMessages":[],"Keys":[]}""",
            JsonSerializer.Serialize(Result.Ok(42), options));
        Assert.Equal("""{"Value":null,"IsSuccessful":true,"IsFailure":false,"ValidationMessages":[],"Keys":[]}""",
            JsonSerializer.Serialize(Result.Ok<string?>(null), options));
        Assert.Equal("""{"Value":{"Name":"Ada"},"IsSuccessful":true,"IsFailure":false,"ValidationMessages":[],"Keys":[]}""",
            JsonSerializer.Serialize(Result.Ok(new JsonUser("Ada")), options));
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public void NonGenericResult_SerializesUnchanged(string mode)
    {
        var options = Options(mode);

        Assert.Equal("""{"IsSuccessful":true,"IsFailure":false,"ValidationMessages":[],"Keys":[]}""",
            JsonSerializer.Serialize(Result.Ok(), options));
        Assert.Equal(FailedResult, JsonSerializer.Serialize(Result.Error(NotFound), options));
        Assert.Equal("""{"IsSuccessful":false,"IsFailure":true""" + MissingMessages + "}",
            JsonSerializer.Serialize(Result.Error(Missing, [7]), options));
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public void SuccessfulResultOfT_UnderWebDefaults_KeepsTheCamelCaseValueName(string mode)
    {
        Assert.Equal("""{"value":42,"isSuccessful":true,"isFailure":false,"validationMessages":[],"keys":[]}""",
            JsonSerializer.Serialize(Result.Ok(42), Options(mode, JsonSerializerDefaults.Web)));
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public void FailedResultOfT_WritesTheDefaultValue_AheadOfTheFailedResultMembers(string mode)
    {
        var options = Options(mode);

        Assert.Equal("""{"Value":0,""" + FailedResult[1..], JsonSerializer.Serialize(Result.Error<int>(NotFound), options));
        Assert.Equal("""{"Value":null,""" + FailedResult[1..], JsonSerializer.Serialize(Result.Error<JsonUser>(NotFound), options));
        Assert.Equal("""{"Value":null,"IsSuccessful":false,"IsFailure":true""" + MissingMessages + "}",
            JsonSerializer.Serialize(Result.Error<JsonUser>(Missing, [7]), options));
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public void FailedResultOfT_UnderWebDefaults_WritesCamelCaseValue(string mode)
    {
        var json = JsonSerializer.Serialize(Result.Error<string>(NotFound), Options(mode, JsonSerializerDefaults.Web));

        Assert.StartsWith("""{"value":null,"isSuccessful":false,"isFailure":true,"validationMessages":[{""", json);
    }

    [Fact]
    public void FailedResultOfT_StillThrowsFromValue_AfterSerializing()
    {
        var result = Result.Error<int>(NotFound);
        JsonSerializer.Serialize(result);

        Assert.Throws<InvalidOperationException>(() => result.Value);
    }
}
