using System.Text.Json;
using JV.ResultUtilities;
using JV.ResultUtilities.AspNetCore;
using JV.ResultUtilities.Extensions;
using JV.ResultUtilities.ValidationMessage;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace AspNetCoreTests;

/// <summary>
/// Issue #44: through the real pipeline, the problem body groups <c>errors</c> and fills <c>validation[].field</c>
/// from each message's runtime field (<c>ValidationMessage.Field</c>), rendered by
/// <see cref="ResultProblemDetailsOptions.FieldFormat"/>. Keys with only a static <c>FieldName</c> keep the
/// 11.0.0 body.
/// </summary>
public class PerMessageFieldTests
{
    private static readonly ValidationKeyDefinition TagInvalid = ValidationKeyDefinition
        .Create("Tag.Invalid").WithStringParameter("path").WithFieldParameter("path");

    private static readonly ValidationKeyDefinition NameRequired = ValidationKeyDefinition
        .Create("User.NameRequired").WithFieldName("name");

    private static readonly ValidationKeyDefinition EmailInvalid = ValidationKeyDefinition
        .Create("User.EmailInvalid").WithStringParameter("email").WithFieldName("email");

    private static readonly ValidationKeyDefinition Unmapped = ValidationKeyDefinition.Create("Legacy.Locked");

    private static async Task<JsonElement> ThrowAsync(Func<Result> failure, Action<ResultProblemDetailsOptions>? configure = null)
    {
        await using var app = await TestApp.StartAsync(
            s => s.Configure<ResultProblemDetailsOptions>(o => configure?.Invoke(o)),
            a => a.MapGet("/fail", () => failure().ThrowIfFailure()));

        return await TestApp.ReadProblemAsync(await app.Client.GetAsync("/fail"));
    }

    private static string[] Fields(JsonElement body) => body.GetProperty("validation").EnumerateArray()
        .Select(e => e.GetProperty("field").ValueKind == JsonValueKind.Null ? "(null)" : e.GetProperty("field").GetString()!)
        .ToArray();

    private static Result TwoTags() => Result.Create([
        ValidationMessage.Create(TagInvalid, "tags[2]"),
        ValidationMessage.Create(TagInvalid, "tags[5]"),
    ]);

    [Fact]
    public async Task TwoMessagesOfOneKey_WithDifferentRuntimeFields_GetTwoErrorsEntries()
    {
        var body = await ThrowAsync(TwoTags);

        Assert.Equal("""{"tags[2]":["Tag.Invalid"],"tags[5]":["Tag.Invalid"]}""", body.GetProperty("errors").GetRawText());
    }

    [Fact]
    public async Task ValidationField_CarriesTheRuntimeField()
    {
        var body = await ThrowAsync(TwoTags);

        Assert.Equal(["tags[2]", "tags[5]"], Fields(body));
    }

    [Fact]
    public async Task StaticFieldNameKeys_KeepThe11Body()
    {
        // The body these messages produced before #44, verbatim.
        var body = await ThrowAsync(() => Result.Create([
            ValidationMessage.Create(NameRequired),
            ValidationMessage.Create(EmailInvalid, "x"),
            ValidationMessage.Create(EmailInvalid, "y"),
            ValidationMessage.Create(Unmapped),
        ]));

        Assert.Equal("""{"name":["User.NameRequired"],"email":["User.EmailInvalid","User.EmailInvalid"],"":["Legacy.Locked"]}""",
            body.GetProperty("errors").GetRawText());
        Assert.Equal(
            """[{"key":"User.NameRequired","field":"name","message":"User.NameRequired","parameters":{}},""" +
            """{"key":"User.EmailInvalid","field":"email","message":"User.EmailInvalid","parameters":{"email":"x"}},""" +
            """{"key":"User.EmailInvalid","field":"email","message":"User.EmailInvalid","parameters":{"email":"y"}},""" +
            """{"key":"Legacy.Locked","field":null,"message":"Legacy.Locked","parameters":{}}]""",
            body.GetProperty("validation").GetRawText());
    }

    [Fact]
    public async Task Precedence_AtField_ThenFieldParameter_ThenFieldName_ThenUnnamedFieldKey()
    {
        var key = TagInvalid.WithFieldName("tags");

        var body = await ThrowAsync(() => Result.Create([
            ValidationMessage.Create(key, "tags[1]").AtField("override"),
            ValidationMessage.Create(key, "tags[2]"),
            ValidationMessage.Create(key, ""),
            ValidationMessage.Create(Unmapped),
        ]), o => o.UnnamedFieldKey = "_");

        Assert.Equal(["override", "tags[2]", "tags", "(null)"], Fields(body));
        Assert.Equal(["override", "tags[2]", "tags", "_"], body.GetProperty("errors").EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public async Task ResultAtField_ReachesTheBody()
    {
        var body = await ThrowAsync(() => Result.Error(EmailInvalid, "a@").AtField("contacts[3].email"));

        Assert.Equal("""{"contacts[3].email":["User.EmailInvalid"]}""", body.GetProperty("errors").GetRawText());
    }

    [Fact]
    public async Task JsonPointerFormat_ConvertsEveryField_ButNotTheUnnamedKey()
    {
        var body = await ThrowAsync(() => Result.Create([
            ValidationMessage.Create(TagInvalid, "tags[2]"),
            ValidationMessage.Create(EmailInvalid, "a@").AtField("references[0].url"),
            ValidationMessage.Create(EmailInvalid, "b@"),
            ValidationMessage.Create(TagInvalid, "/steps/3/target"),
            ValidationMessage.Create(Unmapped),
        ]), o => o.FieldFormat = ResultFieldFormat.JsonPointer);

        Assert.Equal(["/tags/2", "/references/0/url", "/email", "/steps/3/target", "(null)"], Fields(body));
        Assert.Equal(["/tags/2", "/references/0/url", "/email", "/steps/3/target", ""],
            body.GetProperty("errors").EnumerateObject().Select(p => p.Name));
    }

    [Theory]
    [InlineData(ResultFieldFormat.Name)]
    [InlineData(ResultFieldFormat.JsonPointer)]
    public async Task SensitiveFieldParameter_IsRedactedInErrorsAndValidation(ResultFieldFormat format)
    {
        var key = ValidationKeyDefinition.Create("Secret.Invalid").WithStringParameter("path")
            .WithFieldParameter("path").WithSensitiveParameter("path");

        var body = await ThrowAsync(() => Result.Error(key, "vault[s3cr3t]"), o => o.FieldFormat = format);

        Assert.Equal("""{"***":["Secret.Invalid"]}""", body.GetProperty("errors").GetRawText());
        Assert.Equal(["***"], Fields(body));
        Assert.DoesNotContain("s3cr3t", body.GetRawText());
    }

    [Fact]
    public void RenderField_IsTheFactorysRule()
    {
        var name = new ResultProblemDetailsOptions();
        var pointer = new ResultProblemDetailsOptions { FieldFormat = ResultFieldFormat.JsonPointer };
        var literal = ValidationMessage.Create(TagInvalid, "***");

        Assert.Equal(ResultFieldFormat.Name, name.FieldFormat);
        Assert.Equal("tags[2]", name.RenderField(ValidationMessage.Create(TagInvalid, "tags[2]")));
        Assert.Equal("/tags/2", pointer.RenderField(ValidationMessage.Create(TagInvalid, "tags[2]")));
        Assert.Equal("/***", pointer.RenderField(literal));
        Assert.Null(pointer.RenderField(ValidationMessage.Create(Unmapped)));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ResultProblemDetailsOptions { FieldFormat = (ResultFieldFormat)42 }.RenderField(literal));
    }
}
