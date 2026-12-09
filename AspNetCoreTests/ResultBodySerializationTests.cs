using System.Net;
using JV.ResultUtilities;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace AspNetCoreTests;

/// <summary>
/// Issue #55: a minimal API that returns a failed <see cref="Result{TValue}"/> as a plain JSON body answered 500,
/// because the serializer called <c>Value</c>, which throws on a failed result.
/// </summary>
public class ResultBodySerializationTests
{
    private const string FailedMembers =
        ""","isSuccessful":false,"isFailure":true,"validationMessages":[{"translationKey":"Gadget.NameRequired",""";

    private static Task<TestApp> StartAsync() => TestApp.StartAsync(_ => { }, app =>
    {
        app.MapGet("/ok/failed", () => Results.Ok(Result.Error<string>(GadgetKeys.NameRequired)));
        app.MapGet("/json/failed", () => TypedResults.Json(Result.Error<int>(GadgetKeys.NameRequired)));
        app.MapGet("/ok/succeeded", () => Results.Ok(Result.Ok(42)));
    });

    [Theory]
    [InlineData("/ok/failed", """{"value":null""")]
    [InlineData("/json/failed", """{"value":0""")]
    public async Task FailedResultOfT_AsJsonBody_Answers200WithTheFailure(string path, string valueMember)
    {
        await using var app = await StartAsync();

        var response = await app.Client.GetAsync(path);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.StartsWith(valueMember + FailedMembers, body);
        Assert.Equal(0, app.ExceptionHandlerInvocations);
    }

    [Fact]
    public async Task SuccessfulResultOfT_AsJsonBody_KeepsItsCamelCaseShape()
    {
        await using var app = await StartAsync();

        var body = await app.Client.GetStringAsync("/ok/succeeded");

        Assert.Equal("""{"value":42,"isSuccessful":true,"isFailure":false,"validationMessages":[],"keys":[]}""", body);
    }
}
