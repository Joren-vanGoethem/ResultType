using System.Net;
using System.Net.Http.Headers;
using JV.ResultUtilities;
using JV.ResultUtilities.AspNetCore;
using JV.ResultUtilities.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace AspNetCoreTests;

/// <summary>Answers the same failure by throwing or through <c>ResultProblem</c>, from one route.</summary>
[ApiController]
[Route("answered-gadgets")]
public sealed class AnsweredGadgetsController : ControllerBase
{
    [HttpGet("{id:guid}")]
    public IActionResult Get(Guid id, [FromQuery(Name = "throw")] bool shouldThrow, int? status)
    {
        var failure = Result.Error(GadgetKeys.NotFound, id);
        if (shouldThrow)
            failure.ThrowIfFailure();

        return this.ResultProblem(failure, status);
    }

    [HttpGet("ok")]
    public IActionResult Successful() => this.ResultProblem(Result.Ok());
}

/// <summary>Issue #41: <c>ControllerBase.ResultProblem(failure)</c> answers as a thrown failure does.</summary>
public class ResultControllerProblemTests
{
    private static readonly Guid Id = Guid.Parse("3f2c0000-0000-0000-0000-000000000041");

    private static Task<TestApp> StartAsync(Action<IServiceCollection>? services = null) => TestApp.StartAsync(
        s =>
        {
            s.AddControllers().AddApplicationPart(typeof(TestApp).Assembly);
            services?.Invoke(s);
        },
        app =>
        {
            PinnedTrace.Use(app);
            app.MapControllers();
        });

    [Fact]
    public async Task ResultProblem_AnswersTheStatusAndBodyOfTheThrownFailure()
    {
        await using var app = await StartAsync(PinnedTrace.WithoutProbe);

        var (thrown, expected) = await PinnedTrace.GetAsync(app.Client, $"/answered-gadgets/{Id}?throw=true");
        var (returned, actual) = await PinnedTrace.GetAsync(app.Client, $"/answered-gadgets/{Id}");

        Assert.Equal(HttpStatusCode.NotFound, returned.StatusCode);
        Assert.Equal(thrown.StatusCode, returned.StatusCode);
        // MVC's output formatter adds "; charset=utf-8", as it does for ControllerBase.Problem().
        Assert.Equal("application/problem+json", returned.Content.Headers.ContentType?.MediaType);
        Assert.Equal(thrown.Content.Headers.ContentType?.MediaType, returned.Content.Headers.ContentType?.MediaType);
        Assert.Contains($"\"traceId\":\"{PinnedTrace.TraceId}\"", actual);
        Assert.Equal(expected, actual);
        Assert.Equal(1, app.ExceptionHandlerInvocations);
    }

    [Fact]
    public async Task ResultProblem_RunsCustomizeProblemDetails_WithoutAnException()
    {
        await using var app = await StartAsync();

        var (_, body) = await PinnedTrace.GetAsync(app.Client, $"/answered-gadgets/{Id}");

        Assert.Contains("\"exceptionSeen\":false", body);
        Assert.Equal(0, app.ExceptionHandlerInvocations);
    }

    [Fact]
    public async Task ResultProblem_WritesTheTraceIdHeader()
    {
        await using var app = await StartAsync(s =>
            s.Configure<ResultProblemDetailsOptions>(o => o.TraceIdResponseHeader = "X-Trace-Id"));

        var (response, body) = await PinnedTrace.GetAsync(app.Client, $"/answered-gadgets/{Id}");

        var traceId = Assert.Single(response.Headers.GetValues("X-Trace-Id"));
        Assert.Contains($"\"traceId\":\"{traceId}\"", body);
    }

    [Fact]
    public async Task ResultProblem_WithStatusCode_AnswersThatStatus()
    {
        await using var app = await StartAsync();

        var (response, _) = await PinnedTrace.GetAsync(app.Client, $"/answered-gadgets/{Id}?status=410");

        Assert.Equal(HttpStatusCode.Gone, response.StatusCode);
        var body = await TestApp.ReadProblemAsync(response);
        Assert.Equal(410, body.GetProperty("status").GetInt32());
        Assert.Equal("Gone", body.GetProperty("title").GetString());
    }

    [Fact]
    public async Task ResultProblem_ForAClientThatDoesNotAcceptJson_StillWritesTheJsonBody()
    {
        await using var app = await StartAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/answered-gadgets/{Id}");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/html"));

        var response = await app.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("Gadget.NotFound", (await TestApp.ReadProblemAsync(response)).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task ResultProblem_OnASuccessfulResult_Throws()
    {
        await using var app = await StartAsync();

        var response = await app.Client.GetAsync("/answered-gadgets/ok");

        // The InvalidOperationException is not a ResultException, so the framework's 500 answers it.
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
    }
}
