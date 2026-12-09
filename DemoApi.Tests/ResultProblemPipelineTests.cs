using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace DemoApi.Tests;

/// <summary>
/// The controller twin of <see cref="ResultPipelineTests.KeyWithHttpStatus404_AnswersNotFoundProblem"/>:
/// <c>this.ResultProblem(result)</c> answers the same translated 404 problem body without throwing.
/// </summary>
public class ResultProblemPipelineTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;

    public ResultProblemPipelineTests(WebApplicationFactory<Program> factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task ResultProblem_AnswersTheThrownProblemBody()
    {
        var id = Guid.NewGuid();

        var thrown = await _client.GetAsync($"/results/{id}");
        var response = await _client.GetAsync($"/results/{id}/without-throwing");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(thrown.StatusCode, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType!.MediaType);

        var expected = await thrown.Content.ReadFromJsonAsync<JsonElement>();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal($"User '{id}' was not found.", body.GetProperty("detail").GetString());
        Assert.Equal($"GET /results/{id}/without-throwing", body.GetProperty("instance").GetString());
        foreach (var member in new[] { "type", "title", "status", "detail", "errors", "validation" })
            Assert.Equal(expected.GetProperty(member).GetRawText(), body.GetProperty(member).GetRawText());
    }
}
