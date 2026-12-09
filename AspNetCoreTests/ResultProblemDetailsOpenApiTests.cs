using System.Text.Json.Nodes;
using JV.ResultUtilities.AspNetCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;

namespace AspNetCoreTests;

public sealed record OpenApiOwnError(string Reason);

[ApiController]
[Route("openapi-gadgets")]
public sealed class OpenApiGadgetsController : ControllerBase
{
    [HttpGet("{id:int}")]
    [ProducesResponseType<int>(200)]
    [ProducesResponseType(404)]
    [ProducesResponseType(500)]
    [ProducesResponseType<OpenApiOwnError>(422)]
    public IActionResult Get(int id) => Ok(id);
}

/// <summary>Issue #49: <c>AddResultProblemDetailsOpenApi()</c> documents error responses as <see cref="ResultProblemDetails"/>.</summary>
public class ResultProblemDetailsOpenApiTests
{
    private const string ProblemJson = "application/problem+json";
    private const string ResultProblemRef = "#/components/schemas/ResultProblemDetails";

    private static Task<TestApp> StartAsync(Action<IServiceCollection> openApi) => TestApp.StartAsync(
        s =>
        {
            s.AddControllers().AddApplicationPart(typeof(TestApp).Assembly);
            openApi(s);
        },
        app =>
        {
            app.MapOpenApi();
            app.MapControllers();
            app.MapGet("/openapi-minimal/produces/{id:int}", (int id) => id).Produces(404).Produces(503);
            app.MapGet("/openapi-minimal/problem/{id:int}", (int id) => id).ProducesProblem(409);
            app.MapGet("/openapi-minimal/own/{id:int}", (int id) => id).Produces<OpenApiOwnError>(409);
            app.MapGet("/openapi-minimal/validation/{id:int}", (int id) => id).ProducesValidationProblem();
        });

    private static Task<TestApp> StartWithTransformerAsync() => StartAsync(s =>
    {
        s.AddOpenApi();
        s.AddResultProblemDetailsOpenApi();
    });

    private static async Task<JsonNode> GetDocumentAsync(TestApp app, string name = "v1") =>
        JsonNode.Parse(await app.Client.GetStringAsync($"/openapi/{name}.json"))!;

    private static JsonNode Response(JsonNode document, string path, string status) =>
        document["paths"]![path]!["get"]!["responses"]![status]!;

    private static string? SchemaRef(JsonNode response, string contentType) =>
        response["content"]?[contentType]?["schema"]?["$ref"]?.GetValue<string>();

    [Fact]
    public async Task ControllerAction_ProducesResponseType404_DocumentsResultProblemDetails()
    {
        await using var app = await StartWithTransformerAsync();
        var document = await GetDocumentAsync(app);

        var notFound = Response(document, "/openapi-gadgets/{id}", "404");
        Assert.Equal(ResultProblemRef, SchemaRef(notFound, ProblemJson));
        // MVC lists its output formats for the ProblemDetails it infers; each one now carries the Result body.
        Assert.All(notFound["content"]!.AsObject(), media => Assert.Equal(ResultProblemRef, media.Value!["schema"]!["$ref"]!.GetValue<string>()));
        Assert.Equal(ResultProblemRef, SchemaRef(Response(document, "/openapi-gadgets/{id}", "500"), ProblemJson));
    }

    [Fact]
    public async Task MinimalApi_ProducesAndProducesProblem_DocumentResultProblemDetails()
    {
        await using var app = await StartWithTransformerAsync();
        var document = await GetDocumentAsync(app);

        Assert.Equal(ResultProblemRef, SchemaRef(Response(document, "/openapi-minimal/produces/{id}", "404"), ProblemJson));
        Assert.Equal(ResultProblemRef, SchemaRef(Response(document, "/openapi-minimal/produces/{id}", "503"), ProblemJson));
        Assert.Equal(ResultProblemRef, SchemaRef(Response(document, "/openapi-minimal/problem/{id}", "409"), ProblemJson));
    }

    [Fact]
    public async Task ResponsesThatDeclareTheirOwnSchema_KeepIt()
    {
        await using var app = await StartWithTransformerAsync();
        var document = await GetDocumentAsync(app);

        var own = Response(document, "/openapi-minimal/own/{id}", "409");
        Assert.Equal("#/components/schemas/OpenApiOwnError", SchemaRef(own, "application/json"));
        Assert.Null(own["content"]![ProblemJson]);
        Assert.Equal("#/components/schemas/OpenApiOwnError",
            SchemaRef(Response(document, "/openapi-gadgets/{id}", "422"), "application/json"));
        Assert.Equal("#/components/schemas/HttpValidationProblemDetails",
            SchemaRef(Response(document, "/openapi-minimal/validation/{id}", "400"), ProblemJson));
        Assert.Null(Response(document, "/openapi-gadgets/{id}", "200")["content"]!["application/json"]!["schema"]!["$ref"]);
    }

    [Fact]
    public async Task ResultProblemDetailsSchema_HasEveryMemberThePackageWrites()
    {
        await using var app = await StartWithTransformerAsync();
        var document = await GetDocumentAsync(app);

        var properties = document["components"]!["schemas"]!["ResultProblemDetails"]!["properties"]!.AsObject();
        Assert.Equal(
            ["type", "title", "status", "detail", "instance", "traceId", "requestId", "errors", "validation", "code"],
            properties.Select(p => p.Key));
        var entry = properties["validation"]!["items"]!["properties"]!.AsObject();
        Assert.Equal(["key", "field", "message", "parameters", "code"], entry.Select(p => p.Key));
    }

    [Fact]
    public async Task WithoutTheTransformer_ErrorResponsesKeepTheFrameworkSchema()
    {
        await using var app = await StartAsync(s => s.AddOpenApi());
        var document = await GetDocumentAsync(app);

        Assert.Equal("#/components/schemas/ProblemDetails", SchemaRef(Response(document, "/openapi-gadgets/{id}", "404"), "application/json"));
        Assert.Null(Response(document, "/openapi-minimal/produces/{id}", "404")["content"]);
        Assert.Null(document["components"]!["schemas"]!["ResultProblemDetails"]);
    }

    [Fact]
    public async Task RegisteredBeforeAddOpenApi_AppliesToEveryDocument()
    {
        await using var app = await StartAsync(s =>
        {
            s.AddResultProblemDetailsOpenApi();
            s.AddOpenApi();
            s.AddOpenApi("internal");
        });

        foreach (var name in new[] { "v1", "internal" })
        {
            var document = await GetDocumentAsync(app, name);
            Assert.Equal(ResultProblemRef, SchemaRef(Response(document, "/openapi-minimal/produces/{id}", "404"), ProblemJson));
        }
    }

    [Fact]
    public void AddResultProblemDetailsOpenApi_CalledTwice_RegistersTheTransformerOnce()
    {
        var services = new ServiceCollection();

        services.AddResultProblemDetailsOpenApi();
        services.AddResultProblemDetailsOpenApi();

        Assert.Single(services, d => d.ServiceType == typeof(ResultProblemDetailsOperationTransformer));
        Assert.Single(services, d => d.ServiceType == typeof(Microsoft.Extensions.Options.IConfigureOptions<OpenApiOptions>));
    }
}
