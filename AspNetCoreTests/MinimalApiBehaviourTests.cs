using System.Net;
using System.Net.Http.Json;
using System.Text;
using JV.ResultUtilities;
using JV.ResultUtilities.AspNetCore;
using JV.ResultUtilities.Extensions;
using JV.ResultUtilities.Validation;
using JV.ResultUtilities.ValidationMessage;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.Extensions.DependencyInjection;

namespace AspNetCoreTests;

/// <summary>A second validated argument, bound from the query string.</summary>
public record GadgetQuery(string Tag)
{
    public static ValueTask<GadgetQuery?> BindAsync(HttpContext context) =>
        ValueTask.FromResult<GadgetQuery?>(new GadgetQuery(context.Request.Query["tag"].ToString()));
}

internal sealed class GadgetQueryValidator : AbstractValidator<GadgetQuery>
{
    public static readonly ValidationKeyDefinition TagRequired = ValidationKeyDefinition.Create("Gadget.TagRequired");

    public GadgetQueryValidator()
    {
        RuleFor(x => x.Tag).NotEmpty().WithMessage(TagRequired);
    }
}

/// <summary>Counts how often the container builds <see cref="RequestScopedDependency"/>.</summary>
internal sealed class ConstructionCounter
{
    public int Count;
}

internal sealed class RequestScopedDependency
{
    public RequestScopedDependency(ConstructionCounter counter) => Interlocked.Increment(ref counter.Count);
}

/// <summary>Records every dependency instance a validator or a handler saw, in order.</summary>
internal sealed class SeenDependencies
{
    public List<RequestScopedDependency> ByValidator { get; } = [];
    public List<RequestScopedDependency> ByHandler { get; } = [];
}

/// <summary>A scoped validator with a scoped dependency, as a validator that queries a DbContext would be.</summary>
internal sealed class ScopedThingValidator(RequestScopedDependency dependency, SeenDependencies seen) : IValidator
{
    public Type ValidatedType => typeof(CreateThing);

    public ResultType ValidateObject(object instance) => Result.Ok();

    public Task<ResultType> ValidateObjectAsync(object instance, CancellationToken cancellationToken)
    {
        seen.ByValidator.Add(dependency);
        return Task.FromResult<ResultType>(Result.Ok());
    }
}

public class MinimalApiBehaviourTests
{
    private static readonly CreateGadget InvalidGadget = new("", "not-an-email");
    private static readonly CreateGadget ValidGadget = new("Lamp", "lamp@example.com");

    private static Task<TestApp> StartWithBothValidatorsAsync() => TestApp.StartAsync(
        services => services.AddResultValidator<GadgetQueryValidator>().AddResultValidator<CreateGadgetValidator>(),
        app => app.MapPost("/gadgets", (GadgetQuery query, CreateGadget body) => TypedResults.Ok(body.Name))
            .WithResultValidation());

    private static string[] Keys(System.Text.Json.JsonElement problem) =>
        problem.GetProperty("validation").EnumerateArray().Select(e => e.GetProperty("key").GetString()!).ToArray();

    [Fact]
    public async Task TwoValidatedArguments_TheFirstFailureWins()
    {
        await using var app = await StartWithBothValidatorsAsync();

        var response = await app.Client.PostAsJsonAsync("/gadgets?tag=", InvalidGadget);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["Gadget.TagRequired"], Keys(await TestApp.ReadProblemAsync(response)));
    }

    [Fact]
    public async Task TwoValidatedArguments_TheSecondIsValidatedWhenTheFirstPasses()
    {
        await using var app = await StartWithBothValidatorsAsync();

        var response = await app.Client.PostAsJsonAsync("/gadgets?tag=lamps", InvalidGadget);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["Gadget.NameRequired", "Gadget.EmailInvalid"], Keys(await TestApp.ReadProblemAsync(response)));
    }

    [Fact]
    public async Task NullArgument_IsSkipped()
    {
        await using var app = await TestApp.StartAsync(
            services => services.AddResultValidator<CreateGadgetValidator>(),
            a => a.MapPost("/gadgets", (CreateGadget? body) => TypedResults.Ok(body?.Name ?? "none")).WithResultValidation());

        var response = await app.Client.PostAsync("/gadgets", new StringContent("", Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("none", await response.Content.ReadFromJsonAsync<string>());
    }

    [Fact]
    public async Task ScopedValidator_TakesItsDependencyFromTheRequestScope()
    {
        var counter = new ConstructionCounter();
        var seen = new SeenDependencies();
        await using var app = await TestApp.StartAsync(
            services => services.AddSingleton(counter).AddSingleton(seen)
                .AddScoped<RequestScopedDependency>().AddScoped<IValidator, ScopedThingValidator>(),
            a => a.MapPost("/things", (CreateThing thing, RequestScopedDependency dependency) =>
            {
                seen.ByHandler.Add(dependency);
                return Results.NoContent();
            }).WithResultValidation());

        await app.Client.PostAsJsonAsync("/things", new CreateThing("a"));
        var afterFirst = counter.Count;
        var second = await app.Client.PostAsJsonAsync("/things", new CreateThing("b"));

        Assert.Equal(HttpStatusCode.NoContent, second.StatusCode);
        Assert.Equal(1, counter.Count - afterFirst);
        Assert.Equal(seen.ByHandler, seen.ByValidator);
        Assert.NotSame(seen.ByValidator[0], seen.ByValidator[1]);
    }

    [Fact]
    public async Task CustomizeProblemDetails_RunsOnEveryPath_WithTheExceptionOnlyWhenThrown()
    {
        var id = Guid.NewGuid();
        await using var minimal = await TestApp.StartAsync(
            services => services.AddResultValidator<CreateGadgetValidator>(),
            app =>
            {
                app.MapPost("/gadgets", (CreateGadget body) => TypedResults.Ok(body.Name)).WithResultValidation();
                app.MapGet("/gadgets/{id:guid}", (Guid id) => Result.Error(GadgetKeys.NotFound, id).ToProblemResult());
            });
        await using var thrown = await TestApp.StartMvcAsync(_ => { });

        var filtered = await TestApp.ReadProblemAsync(await minimal.Client.PostAsJsonAsync("/gadgets", InvalidGadget));
        var returned = await TestApp.ReadProblemAsync(await minimal.Client.GetAsync($"/gadgets/{id}"));
        var handled = await TestApp.ReadProblemAsync(await thrown.Client.GetAsync($"/gadgets/{id}"));

        Assert.False(filtered.GetProperty("exceptionSeen").GetBoolean());
        Assert.False(returned.GetProperty("exceptionSeen").GetBoolean());
        Assert.True(handled.GetProperty("exceptionSeen").GetBoolean());
    }

    [Fact]
    public async Task NewPaths_LogUnderTheFactoryCategory_TheThrownPathUnderTheHandler()
    {
        var id = Guid.NewGuid();
        await using var returned = await TestApp.StartAsync(_ => { },
            app => app.MapGet("/gadgets/{id:guid}", (Guid id) => Result.Error(GadgetKeys.NotFound, id).ToProblemResult()));
        await using var thrown = await TestApp.StartMvcAsync(_ => { });

        await returned.Client.GetAsync($"/gadgets/{id}");
        await thrown.Client.GetAsync($"/gadgets/{id}");

        Assert.Equal(typeof(ResultProblemDetailsFactory).FullName, RejectionCategory(returned));
        Assert.Equal(typeof(ResultExceptionHandler).FullName, RejectionCategory(thrown));
    }

    private static string RejectionCategory(TestApp app) =>
        app.Logs.Single(e => e.Message.Contains("rejected with 404: Gadget.NotFound")).Category;

    [Fact]
    public async Task ToProblemResult_WritesJson_EvenWhenAcceptAsksForHtml()
    {
        await using var app = await TestApp.StartAsync(_ => { },
            a => a.MapGet("/gadgets/{id:guid}", (Guid id) => Result.Error(GadgetKeys.NotFound, id).ToProblemResult()));
        var request = new HttpRequestMessage(HttpMethod.Get, $"/gadgets/{Guid.NewGuid()}");
        request.Headers.Accept.ParseAdd("text/html");

        var response = await app.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(["Gadget.NotFound"], Keys(await TestApp.ReadProblemAsync(response)));
    }

    [Fact]
    public async Task Group_DescribesAndFiltersOnlyEndpointsWithAValidatedParameter()
    {
        await using var app = await TestApp.StartAsync(
            services => services.AddResultValidator<CreateGadgetValidator>()
                .Configure<ResultProblemDetailsOptions>(o => o.DefaultStatusCode = 422),
            a =>
            {
                var group = a.MapGroup("/api").WithResultValidation();
                group.MapPost("/gadgets", (CreateGadget body) => TypedResults.Ok(body.Name));
                group.MapGet("/ping", () => "pong");
            });

        var response = await app.Client.PostAsJsonAsync("/api/gadgets", InvalidGadget);
        var ping = await app.Client.GetStringAsync("/api/ping");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("pong", ping);
        var described = Assert.Single(ProblemResponses(app.Endpoint("/api/gadgets")));
        Assert.Equal(422, described.StatusCode);
        Assert.Empty(ProblemResponses(app.Endpoint("/api/ping")));
    }

    private static IEnumerable<IProducesResponseTypeMetadata> ProblemResponses(Endpoint endpoint) =>
        endpoint.Metadata.OfType<IProducesResponseTypeMetadata>().Where(m => m.Type == typeof(ResultProblemDetails));

    [Fact]
    public async Task ValidBodies_ReachTheHandler_WithBothValidatorsRegistered()
    {
        await using var app = await StartWithBothValidatorsAsync();

        var response = await app.Client.PostAsJsonAsync("/gadgets?tag=lamps", ValidGadget);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
