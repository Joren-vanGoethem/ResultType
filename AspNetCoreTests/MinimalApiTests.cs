using System.Net;
using System.Net.Http.Json;
using JV.ResultUtilities;
using JV.ResultUtilities.AspNetCore;
using JV.ResultUtilities.Extensions;
using JV.ResultUtilities.Validation;
using JV.ResultUtilities.ValidationMessage;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace AspNetCoreTests;

public record CreateGadget(string Name, string Email);

internal static class GadgetKeys
{
    public static readonly ValidationKeyDefinition NameRequired = ValidationKeyDefinition.Create("Gadget.NameRequired");

    public static readonly ValidationKeyDefinition EmailInvalid = ValidationKeyDefinition
        .Create("Gadget.EmailInvalid").WithStringParameter("Email");

    public static readonly ValidationKeyDefinition NotFound = ValidationKeyDefinition
        .Create("Gadget.NotFound").WithGuidParameter("Id").WithHttpStatus(404);
}

internal sealed class CreateGadgetValidator : AbstractValidator<CreateGadget>
{
    public CreateGadgetValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage(GadgetKeys.NameRequired);
        RuleFor(x => x.Email).Must(email => email.Contains('@')).WithMessage(GadgetKeys.EmailInvalid, x => x.Email);
    }
}

/// <summary>The MVC path the minimal API body is compared against.</summary>
[ApiController]
[Route("gadgets")]
public sealed class GadgetsController : ControllerBase
{
    [HttpPost]
    public IActionResult Create(CreateGadget request) => Ok(request.Name);

    [HttpGet("{id:guid}")]
    public IActionResult Get(Guid id)
    {
        Result.Error(GadgetKeys.NotFound, id).ThrowIfFailure();
        return Ok();
    }
}

public class MinimalApiTests
{
    private static readonly CreateGadget InvalidGadget = new("", "not-an-email");

    private static Task<TestApp> StartMinimalAsync(Action<WebApplication> map) =>
        TestApp.StartAsync(services => services.AddResultValidator<CreateGadgetValidator>(), map);

    private static void MapCreateGadget(WebApplication app) =>
        app.MapPost("/gadgets", (CreateGadget request) => TypedResults.Ok(request.Name)).WithResultValidation();

    private static IResult FindGadget(Guid id)
    {
        Result<string> result = Result.Error<string>(GadgetKeys.NotFound, id);
        return result.IsSuccessful ? Results.Ok(result.Value) : result.ToProblemResult();
    }

    [Fact]
    public async Task InvalidBody_AnswersTheMvcProblemBody_WithoutThrowing()
    {
        await using var mvc = await TestApp.StartMvcAsync(services => services.AddResultValidator<CreateGadgetValidator>());
        await using var minimal = await StartMinimalAsync(MapCreateGadget);

        var expected = await mvc.Client.PostAsJsonAsync("/gadgets", InvalidGadget);
        var actual = await minimal.Client.PostAsJsonAsync("/gadgets", InvalidGadget);

        Assert.Equal(HttpStatusCode.BadRequest, actual.StatusCode);
        Assert.Equal(expected.StatusCode, actual.StatusCode);
        var body = await TestApp.ReadProblemAsync(actual);
        TestApp.AssertSameProblem(await TestApp.ReadProblemAsync(expected), body);
        Assert.True(body.GetProperty("errors").TryGetProperty("Name", out _));
        Assert.True(body.GetProperty("errors").TryGetProperty("Email", out _));
        Assert.Equal(2, body.GetProperty("validation").GetArrayLength());
        Assert.Equal(1, mvc.ExceptionHandlerInvocations);
        Assert.Equal(0, minimal.ExceptionHandlerInvocations);
    }

    [Fact]
    public async Task ValidBody_ReachesTheHandler()
    {
        await using var minimal = await StartMinimalAsync(MapCreateGadget);

        var response = await minimal.Client.PostAsJsonAsync("/gadgets", new CreateGadget("Lamp", "lamp@example.com"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Lamp", await response.Content.ReadFromJsonAsync<string>());
    }

    [Fact]
    public async Task RouteGroup_ValidatesEveryEndpointInIt()
    {
        await using var minimal = await StartMinimalAsync(app => app.MapGroup("/api").WithResultValidation()
            .MapPost("/gadgets", (CreateGadget request) => TypedResults.Ok(request.Name)));

        var response = await minimal.Client.PostAsJsonAsync("/api/gadgets", InvalidGadget);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await TestApp.ReadProblemAsync(response);
        Assert.Equal(2, body.GetProperty("validation").GetArrayLength());
    }

    [Fact]
    public async Task WithResultValidation_PassesRequestAbortedToTheValidator()
    {
        var validator = new TokenRecordingValidator();
        CancellationToken? requestAborted = null;
        await using var minimal = await TestApp.StartAsync(
            services => services.AddSingleton<IValidator>(validator),
            app => app.MapPost("/things", (CreateThing thing, HttpContext context) =>
            {
                requestAborted = context.RequestAborted;
                return Results.NoContent();
            }).WithResultValidation());

        var response = await minimal.Client.PostAsJsonAsync("/things", new CreateThing("x"));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.True(requestAborted?.CanBeCanceled);
        Assert.Equal(requestAborted, validator.SeenToken);
    }

    [Fact]
    public async Task ToProblemResult_AnswersTheExceptionHandlerBody_WithoutThrowing()
    {
        var id = Guid.NewGuid();
        await using var thrown = await TestApp.StartMvcAsync(_ => { });
        await using var returned = await TestApp.StartAsync(_ => { }, app => app.MapGet("/gadgets/{id:guid}", FindGadget));

        var expected = await thrown.Client.GetAsync($"/gadgets/{id}");
        var actual = await returned.Client.GetAsync($"/gadgets/{id}");

        Assert.Equal(HttpStatusCode.NotFound, actual.StatusCode);
        TestApp.AssertSameProblem(await TestApp.ReadProblemAsync(expected), await TestApp.ReadProblemAsync(actual));
        Assert.Equal(1, thrown.ExceptionHandlerInvocations);
        Assert.Equal(0, returned.ExceptionHandlerInvocations);
    }

    [Fact]
    public async Task ToProblemResult_FitsATypedResultsUnion_AndDescribesTheProblemResponse()
    {
        var id = Guid.NewGuid();
        await using var returned = await TestApp.StartAsync(_ => { }, app => app.MapGet("/gadgets/{id:guid}",
            Results<Ok<string>, ResultProblemHttpResult> (Guid id) =>
            {
                Result<string> result = Result.Error<string>(GadgetKeys.NotFound, id);
                return result.IsSuccessful ? TypedResults.Ok(result.Value) : result.ToProblemResult();
            }));

        var response = await returned.Client.GetAsync($"/gadgets/{id}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("Gadget.NotFound", (await TestApp.ReadProblemAsync(response)).GetProperty("validation")[0].GetProperty("key").GetString());
        var produces = returned.Endpoints.Single().Metadata.OfType<IProducesResponseTypeMetadata>();
        Assert.Contains(produces, m => m.StatusCode == 400 && m.Type == typeof(ResultProblemDetails)
                                       && m.ContentTypes.Contains("application/problem+json"));
    }

    [Fact]
    public async Task WithResultValidation_DescribesTheProblemResponse()
    {
        await using var minimal = await StartMinimalAsync(MapCreateGadget);

        var produces = minimal.Endpoints.Single().Metadata.OfType<IProducesResponseTypeMetadata>();

        Assert.Contains(produces, m => m.StatusCode == 400 && m.Type == typeof(ResultProblemDetails));
    }

    [Fact]
    public void ToProblemResult_OnASuccessfulResult_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => Result.Ok().ToProblemResult());
        Assert.Throws<InvalidOperationException>(() => Result.Ok(42).ToProblemResult());
    }

    [Fact]
    public void ToProblemResult_KeepsTheFailure()
    {
        var failed = Result.Error(GadgetKeys.NameRequired);

        var problem = failed.ToProblemResult();

        Assert.Same(failed, problem.Failure);
        Assert.Equal("application/problem+json", problem.ContentType);
    }
}
