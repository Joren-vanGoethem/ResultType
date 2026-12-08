using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace DemoApi.Tests;

/// <summary>
/// End-to-end proof that the minimal API endpoints under <c>/minimal/users</c> answer with the body the
/// controller under <c>/results</c> answers with, through the real pipeline and the resx translator.
/// </summary>
public class MinimalApiPipelineTests : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly string[] PerRequestMembers = ["traceId", "requestId", "instance"];

    private readonly HttpClient _client;

    public MinimalApiPipelineTests(WebApplicationFactory<Program> factory)
    {
        _client = factory.CreateClient();
    }

    private static async Task<Dictionary<string, string>> ReadProblemAsync(HttpResponseMessage response)
    {
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType!.MediaType);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.EnumerateObject()
            .Where(p => !PerRequestMembers.Contains(p.Name))
            .ToDictionary(p => p.Name, p => p.Value.GetRawText());
    }

    [Fact]
    public async Task InvalidBody_AnswersTheControllerBody()
    {
        var invalid = new { name = "", email = "not-an-email" };

        var controller = await _client.PostAsJsonAsync("/results", invalid);
        var minimal = await _client.PostAsJsonAsync("/minimal/users", invalid);

        Assert.Equal(HttpStatusCode.BadRequest, minimal.StatusCode);
        var body = await ReadProblemAsync(minimal);
        Assert.Equal(await ReadProblemAsync(controller), body);
        Assert.Contains("\"Name\"", body["errors"]);
        Assert.Contains("\"Email\"", body["errors"]);
        Assert.DoesNotContain("User.", body["detail"]);
    }

    [Fact]
    public async Task ValidBody_ReachesTheHandler()
    {
        var response = await _client.PostAsJsonAsync("/minimal/users", new { name = "Jan", email = "jan@example.com" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Jan", await response.Content.ReadFromJsonAsync<string>());
    }

    [Fact]
    public async Task FailedResult_AnswersTheControllerBody_InTheRequestCulture()
    {
        var id = Guid.NewGuid();

        var controller = await _client.SendAsync(Dutch($"/results/{id}"));
        var minimal = await _client.SendAsync(Dutch($"/minimal/users/{id}"));

        Assert.Equal(HttpStatusCode.NotFound, minimal.StatusCode);
        var body = await ReadProblemAsync(minimal);
        Assert.Equal(await ReadProblemAsync(controller), body);
        Assert.Equal($"\"Gebruiker '{id}' is niet gevonden.\"", body["detail"]);
    }

    private static HttpRequestMessage Dutch(string path)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.AcceptLanguage.ParseAdd("nl");
        return request;
    }
}
