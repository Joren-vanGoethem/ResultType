using System.Net;
using JV.ResultUtilities;
using JV.ResultUtilities.AspNetCore;
using JV.ResultUtilities.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace AspNetCoreTests;

/// <summary>
/// Pins the two per-request members of a problem body, so two responses can be compared byte for byte:
/// <c>requestId</c> through <see cref="HttpContext.TraceIdentifier"/>, and <c>traceId</c> through the
/// <c>traceparent</c> header the request <c>Activity</c> takes its trace id from (or the request id, when
/// no <c>Activity</c> is started).
/// </summary>
internal static class PinnedTrace
{
    public const string TraceId = "0af7651916cd43dd8448eb211c80319c";
    public const string RequestId = "req-41";

    /// <summary>Runs inside the exception handler middleware; the property it sets outlives the throw.</summary>
    public static void Use(WebApplication app) => app.Use((context, next) =>
    {
        context.TraceIdentifier = RequestId;
        return next(context);
    });

    public static async Task<(HttpResponseMessage Response, string Body)> GetAsync(HttpClient client, string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("traceparent", $"00-{TraceId}-b7ad6b7169203331-01");
        var response = await client.SendAsync(request);
        return (response, await response.Content.ReadAsStringAsync());
    }

    /// <summary>
    /// Clears the <c>exceptionSeen</c> probe <see cref="TestApp"/> adds, which differs by design between a
    /// thrown and a returned failure, so nothing in the body is left to mask.
    /// </summary>
    public static void WithoutProbe(IServiceCollection services) =>
        services.Configure<ProblemDetailsOptions>(o => o.CustomizeProblemDetails = null);
}

/// <summary>Adds <c>tenant</c> to every body the package's factory builds: the shape a host replacement takes.</summary>
internal sealed class TenantProblemDetailsFactory(ResultProblemDetailsFactory inner) : IResultProblemDetailsFactory
{
    public ProblemDetails Create(HttpContext httpContext, ResultType failure, int? statusCode = null)
    {
        var problem = inner.Create(httpContext, failure, statusCode);
        problem.Extensions["tenant"] = "acme";
        return problem;
    }
}

/// <summary>
/// Issue #41: <see cref="IResultProblemDetailsFactory"/> builds the body every answer path writes, so the
/// thrown and the returned paths cannot drift.
/// </summary>
public class ResultProblemDetailsFactoryTests
{
    private static readonly Guid Id = Guid.Parse("3f2c0000-0000-0000-0000-000000000041");

    private static Result Failure() => Result.Error(GadgetKeys.NotFound, Id);

    private static Task<TestApp> StartAsync(Action<IServiceCollection>? services = null) => TestApp.StartAsync(
        s =>
        {
            PinnedTrace.WithoutProbe(s);
            services?.Invoke(s);
        },
        app =>
        {
            PinnedTrace.Use(app);
            app.MapGet("/gadgets/{id:guid}", Answer);
        });

    // One path for every mode, so instance is the same too.
    private static async Task<IResult> Answer(
        Guid id, string mode, HttpContext context, IResultProblemDetailsFactory factory, IProblemDetailsService writer)
    {
        var failure = Result.Error(GadgetKeys.NotFound, id);
        switch (mode)
        {
            case "throw":
                failure.ThrowIfFailure();
                return Results.Ok();
            case "factory":
                var problem = factory.Create(context, failure);
                context.Response.StatusCode = problem.Status!.Value;
                await writer.WriteAsync(new ProblemDetailsContext { HttpContext = context, ProblemDetails = problem });
                return Results.Empty;
            case "result":
                return failure.ToProblemResult();
            default:
                throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown mode.");
        }
    }

    [Theory]
    [InlineData("factory")]
    [InlineData("result")]
    public async Task FactoryAndHandler_WriteByteIdenticalBodies(string mode)
    {
        await using var app = await StartAsync();

        var (thrown, expected) = await PinnedTrace.GetAsync(app.Client, $"/gadgets/{Id}?mode=throw");
        var (returned, actual) = await PinnedTrace.GetAsync(app.Client, $"/gadgets/{Id}?mode={mode}");

        Assert.Equal(HttpStatusCode.NotFound, thrown.StatusCode);
        Assert.Equal(thrown.StatusCode, returned.StatusCode);
        Assert.Equal(thrown.Content.Headers.ContentType, returned.Content.Headers.ContentType);
        Assert.Contains($"\"traceId\":\"{PinnedTrace.TraceId}\"", expected);
        Assert.Contains($"\"requestId\":\"{PinnedTrace.RequestId}\"", expected);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public async Task ReplacedFactory_IsUsedByTheHandlerAndByToProblemResult()
    {
        await using var app = await StartAsync(s => s.AddSingleton<IResultProblemDetailsFactory, TenantProblemDetailsFactory>());

        var (_, thrown) = await PinnedTrace.GetAsync(app.Client, $"/gadgets/{Id}?mode=throw");
        var (_, returned) = await PinnedTrace.GetAsync(app.Client, $"/gadgets/{Id}?mode=result");

        Assert.Contains("\"tenant\":\"acme\"", thrown);
        Assert.Equal(thrown, returned);
    }

    [Fact]
    public async Task ReplacedFactory_IsUsedByWithResultValidation()
    {
        await using var app = await TestApp.StartAsync(
            s => s.AddResultValidator<CreateGadgetValidator>().AddSingleton<IResultProblemDetailsFactory, TenantProblemDetailsFactory>(),
            a => a.MapPost("/gadgets", (CreateGadget request) => TypedResults.Ok(request.Name)).WithResultValidation());

        var response = await app.Client.PostAsync("/gadgets",
            new StringContent("""{"name":"","email":"x"}""", System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("acme", (await TestApp.ReadProblemAsync(response)).GetProperty("tenant").GetString());
    }

    [Fact]
    public void AddResultProblemDetails_RegistersThePackageFactoryUnderTheInterface()
    {
        using var provider = new ServiceCollection().AddLogging().AddResultProblemDetails().BuildServiceProvider();

        Assert.Same(provider.GetRequiredService<ResultProblemDetailsFactory>(), provider.GetRequiredService<IResultProblemDetailsFactory>());
    }

    [Fact]
    public void AddResultProblemDetails_KeepsAFactoryRegisteredBeforeIt()
    {
        using var provider = new ServiceCollection().AddLogging()
            .AddSingleton<IResultProblemDetailsFactory, TenantProblemDetailsFactory>()
            .AddResultProblemDetails().BuildServiceProvider();

        Assert.IsType<TenantProblemDetailsFactory>(provider.GetRequiredService<IResultProblemDetailsFactory>());
    }

    [Fact]
    public void StatusCode_ReplacesTheKeysStatus_AndTypeAndTitleFollowIt()
    {
        var factory = Factory();

        var problem = factory.Create(Context(), Failure(), statusCode: 409);

        Assert.Equal(409, problem.Status);
        Assert.Equal("https://tools.ietf.org/html/rfc9110#section-15.5.10", problem.Type);
        Assert.Equal("Conflict", problem.Title);
        Assert.Equal("Gadget.NotFound", problem.Detail);
    }

    [Fact]
    public void WithoutStatusCode_TheResultOverloadMatchesTheMessagesOverload()
    {
        var factory = Factory();
        var failure = Failure();

        var fromResult = factory.Create(Context(), failure);
        var fromMessages = factory.Create(Context(), failure.ValidationMessages);

        Assert.Equal(404, fromResult.Status);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(fromMessages), System.Text.Json.JsonSerializer.Serialize(fromResult));
    }

    [Theory]
    [InlineData(99)]
    [InlineData(1000)]
    public void StatusCode_OutsideTheHttpRange_Throws(int statusCode)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Factory().Create(Context(), Failure(), statusCode));
    }

    private static ResultProblemDetailsFactory Factory() =>
        new ServiceCollection().AddLogging().AddResultProblemDetails().BuildServiceProvider()
            .GetRequiredService<ResultProblemDetailsFactory>();

    private static DefaultHttpContext Context()
    {
        var context = new DefaultHttpContext { TraceIdentifier = PinnedTrace.RequestId };
        context.Request.Method = "GET";
        context.Request.Path = "/gadgets/1";
        return context;
    }
}
