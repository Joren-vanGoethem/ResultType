using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using JV.ResultUtilities;
using JV.ResultUtilities.AspNetCore;
using JV.ResultUtilities.Extensions;
using JV.ResultUtilities.Validation;
using JV.ResultUtilities.ValidationMessage;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AspNetCoreTests;

internal static class ObservedKeys
{
    public static readonly ValidationKeyDefinition NameRequired = ValidationKeyDefinition.Create("Observed.NameRequired");
}

public sealed record ObservedThing(string Name);

/// <summary>Rejects every <see cref="ObservedThing"/>, to reach <c>WithResultValidation()</c>.</summary>
internal sealed class ObservedThingValidator : AbstractValidator<ObservedThing>
{
    public ObservedThingValidator() => RuleFor(x => x.Name).Must(_ => false).WithMessage(ObservedKeys.NameRequired);
}

[ApiController]
[Route("observed")]
public sealed class ObservedController : ControllerBase
{
    [HttpGet]
    public IActionResult Get() => this.ResultProblem(Result.Error(ObservedKeys.NameRequired));
}

/// <summary>One observed failure, copied out of the context while the request is still alive.</summary>
internal sealed record ObservedFailure(
    string Observer, object Scope, string Path, ResultFailureKind Kind, Exception? Exception, bool HasFailure,
    int? Status, string? TraceId, bool Enriched, bool Customized);

/// <summary>Records every observation, in order, across observers and requests.</summary>
internal sealed class ObservedFailures
{
    public ConcurrentQueue<ObservedFailure> Calls { get; } = new();
}

/// <summary>A scoped dependency an observer takes, as one writing an audit row through a DbContext would.</summary>
internal sealed class AuditScope;

/// <summary>A scoped observer with a scoped dependency; records what it saw.</summary>
internal sealed class AuditObserver(AuditScope scope, ObservedFailures failures) : IResultFailureObserver
{
    public async ValueTask OnFailureAsync(ResultFailureContext context, CancellationToken cancellationToken)
    {
        await Task.Yield();
        var problem = context.ProblemDetails;
        failures.Calls.Enqueue(new ObservedFailure(nameof(AuditObserver), scope, context.HttpContext.Request.Path, context.Kind,
            context.Exception, context.Failure is not null, problem.Status, problem.Extensions["traceId"] as string,
            problem.Extensions.ContainsKey("tenant"), problem.Extensions.ContainsKey("exceptionSeen")));
    }
}

/// <summary>An audit write that fails.</summary>
internal sealed class ThrowingObserver : IResultFailureObserver
{
    public ValueTask OnFailureAsync(ResultFailureContext context, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("audit store unavailable");
}

/// <summary>Marks every Result failure body, so an observer can prove it ran after the enrichers.</summary>
internal sealed class MarkingEnricher : IResultProblemDetailsEnricher
{
    public ValueTask EnrichAsync(ResultProblemEnrichmentContext context, CancellationToken cancellationToken)
    {
        context.ProblemDetails.Extensions["tenant"] = "acme";
        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// Issue #40 through the real pipeline (<c>AddProblemDetails</c> + <c>UseExceptionHandler</c>, TestHost): every
/// answered failure reaches each <see cref="IResultFailureObserver"/> once with the final body, an opted-in
/// unexpected exception answers a generic body without its message, <c>MapException</c> answers a fixed status,
/// and with every option off a non-Result exception keeps the framework's own 500.
/// </summary>
public class FailureObserverUnexpectedExceptionTests
{
    private const string Secret = "secret";
    private const string HandlerCategory = "JV.ResultUtilities.AspNetCore.ResultExceptionHandler";

    private static readonly string[] GenericMembers = ["type", "title", "status", "instance", "traceId", "requestId", "exceptionSeen"];

    private static async Task<(TestApp App, LevelRecordingLoggerProvider Logs, ObservedFailures Observed)> StartAsync(
        Action<ResultProblemDetailsOptions>? options = null, Action<IServiceCollection>? services = null)
    {
        var logs = new LevelRecordingLoggerProvider();
        var observed = new ObservedFailures();
        var app = await TestApp.StartAsync(
            s =>
            {
                s.AddSingleton<ILoggerProvider>(logs);
                s.AddControllers().AddApplicationPart(typeof(TestApp).Assembly);
                s.AddResultValidator<ObservedThingValidator>();
                s.AddSingleton(observed);
                s.AddScoped<AuditScope>();
                s.Configure<ResultProblemDetailsOptions>(o => options?.Invoke(o));
                services?.Invoke(s);
            },
            Map);
        return (app, logs, observed);
    }

    private static void Map(WebApplication app)
    {
        app.MapControllers();
        app.MapGet("/fail/thrown", IResult () => { Result.Error(ObservedKeys.NameRequired).ThrowIfFailure(); return TypedResults.Ok(); });
        app.MapGet("/fail/returned", () => Result.Error(ObservedKeys.NameRequired).ToProblemResult());
        app.MapPost("/fail/validated", (ObservedThing thing) => TypedResults.Ok(thing.Name)).WithResultValidation();
        app.MapGet("/fault", IResult () => throw new InvalidOperationException(Secret));
        app.MapGet("/fault/application", IResult () => throw new ApplicationException(Secret));
        app.MapGet("/fault/argument-null", IResult () => throw new ArgumentNullException(Secret, Secret));
        app.MapGet("/fault/bad-request", IResult () => throw new BadHttpRequestException(Secret, 413));
        app.MapGet("/fault/timeout", IResult () => throw new TaskCanceledException(Secret));
    }

    private static HttpRequestMessage Request(string path) => path == "/fail/validated"
        ? new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent("""{"name":"x"}""") }
        : new HttpRequestMessage(HttpMethod.Get, path);

    private static StringContent JsonContent(string json) => new(json, System.Text.Encoding.UTF8, "application/json");

    private static async Task<string> AssertNoSecretAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(Secret, text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Secret, response.Headers.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Secret, response.Content.Headers.ToString(), StringComparison.OrdinalIgnoreCase);
        return text;
    }

    public static TheoryData<string, ResultFailureKind, int> ObservedPaths => new()
    {
        { "/fail/thrown", ResultFailureKind.ResultFailure, 400 },
        { "/fail/returned", ResultFailureKind.ResultFailure, 400 },
        { "/fail/validated", ResultFailureKind.ResultFailure, 400 },
        { "/observed", ResultFailureKind.ResultFailure, 400 },
        { "/fault", ResultFailureKind.UnexpectedException, 500 },
        { "/fault/application", ResultFailureKind.MappedException, 409 },
    };

    [Theory]
    [MemberData(nameof(ObservedPaths))]
    public async Task ScopedObserver_IsCalledOncePerAnsweredFailure_WithTheFinalProblem(string path, ResultFailureKind kind, int status)
    {
        var (app, _, observed) = await StartAsync(
            o => { o.HandleUnexpectedExceptions = true; o.MapException<ApplicationException>(409); },
            s => s.AddResultFailureObserver<AuditObserver>().AddResultProblemDetailsEnricher<MarkingEnricher>());
        await using var _app = app;

        using var response = await app.Client.SendAsync(Request(path));
        var body = await TestApp.ReadProblemAsync(response);

        Assert.Equal(status, (int)response.StatusCode);
        var call = Assert.Single(observed.Calls);
        Assert.Equal(path, call.Path);
        Assert.Equal(kind, call.Kind);
        Assert.Equal(status, call.Status);
        // The observer saw the body as written: the 32-hex traceId the writer restored and CustomizeProblemDetails' probe.
        Assert.Equal(body.GetProperty("traceId").GetString(), call.TraceId);
        Assert.True(call.Customized);
        // Enrichers run for Result failures only; the observer runs after them.
        Assert.Equal(kind == ResultFailureKind.ResultFailure, call.Enriched);
        Assert.Equal(kind == ResultFailureKind.ResultFailure, call.HasFailure);
        Assert.Equal(path is "/fail/returned" or "/fail/validated" or "/observed", call.Exception is null);
    }

    [Fact]
    public async Task ScopedObserver_IsResolvedPerRequest_AndRegisteringTwiceRunsItOnce()
    {
        var (app, _, observed) = await StartAsync(services: s => s.AddResultFailureObserver<AuditObserver>().AddResultFailureObserver<AuditObserver>());
        await using var _app = app;

        (await app.Client.GetAsync("/fail/thrown")).Dispose();
        (await app.Client.GetAsync("/fail/returned")).Dispose();

        var calls = observed.Calls.ToArray();
        Assert.Equal(["/fail/thrown", "/fail/returned"], calls.Select(c => c.Path));
        Assert.NotSame(calls[0].Scope, calls[1].Scope);
    }

    [Theory]
    [InlineData("/fail/thrown")]
    [InlineData("/fail/returned")]
    [InlineData("/observed")]
    [InlineData("/fault")]
    public async Task ThrowingObserver_IsLogged_AndNeitherChangesTheAnswerNorStopsTheNextObserver(string path)
    {
        var (app, logs, observed) = await StartAsync(
            o => o.HandleUnexpectedExceptions = true,
            s => s.AddResultFailureObserver<ThrowingObserver>().AddResultFailureObserver<AuditObserver>());
        await using var _app = app;

        using var response = await app.Client.GetAsync(path);
        var body = await TestApp.ReadProblemAsync(response);

        var expected = path == "/fault" ? 500 : 400;
        Assert.Equal(expected, (int)response.StatusCode);
        Assert.Equal(expected, body.GetProperty("status").GetInt32());
        Assert.Single(observed.Calls);
        var logged = Assert.Single(logs.Entries, e => e.Category == typeof(IResultFailureObserver).FullName);
        Assert.Equal(LogLevel.Error, logged.Level);
        Assert.Equal("audit store unavailable", logged.Exception?.Message);
        Assert.Contains(typeof(ThrowingObserver).FullName!, logged.Message);
        Assert.DoesNotContain(logs.Entries, e => e.Message.Contains("error handler", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task UnexpectedException_AnswersAGeneric500_WithoutTheMessageInBodyOrHeaders()
    {
        var (app, logs, observed) = await StartAsync(o => { o.HandleUnexpectedExceptions = true; o.TraceIdResponseHeader = "X-Trace-Id"; });
        await using var _app = app;

        using var response = await app.Client.GetAsync("/fault");
        await AssertNoSecretAsync(response);
        var body = await TestApp.ReadProblemAsync(response);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(GenericMembers, body.EnumerateObject().Select(p => p.Name));
        Assert.Equal("https://tools.ietf.org/html/rfc9110#section-15.6.1", body.GetProperty("type").GetString());
        Assert.Equal("Internal Server Error", body.GetProperty("title").GetString());
        Assert.Equal(500, body.GetProperty("status").GetInt32());
        Assert.Equal("GET /fault", body.GetProperty("instance").GetString());
        var traceId = body.GetProperty("traceId").GetString()!;
        Assert.Matches("^[0-9a-f]{32}$", traceId);
        Assert.False(string.IsNullOrEmpty(body.GetProperty("requestId").GetString()));
        Assert.Equal(traceId, response.Headers.GetValues("X-Trace-Id").Single());

        // The handler logs it, once, with the trace id and traceparent; the middleware stays silent for a handled exception.
        var logged = Assert.Single(logs.Entries, e => e.Exception is InvalidOperationException);
        Assert.Equal(HandlerCategory, logged.Category);
        Assert.Equal(LogLevel.Error, logged.Level);
        Assert.Contains(traceId, logged.Message);
        Assert.Matches($"traceparent 00-{traceId}-[0-9a-f]{{16}}-0[0-3]", logged.Message);
        Assert.Contains(typeof(InvalidOperationException).FullName!, logged.Message);
        Assert.Contains(body.GetProperty("requestId").GetString()!, logged.Message);
    }

    [Fact]
    public async Task UnexpectedException_UsesTheConfiguredStatusAndLogLevel()
    {
        var (app, logs, observed) = await StartAsync(o =>
        {
            o.HandleUnexpectedExceptions = true;
            o.UnexpectedExceptionStatus = 503;
            o.UnexpectedExceptionLogLevel = LogLevel.Critical;
        });
        await using var _app = app;

        using var response = await app.Client.GetAsync("/fault");
        var body = await TestApp.ReadProblemAsync(response);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("Service Unavailable", body.GetProperty("title").GetString());
        Assert.Equal(LogLevel.Critical, Assert.Single(logs.Entries, e => e.Exception is InvalidOperationException).Level);
    }

    [Fact]
    public async Task UnexpectedException_ATimeoutThatIsNotAClientAbort_IsAnswered()
    {
        var (app, _, observed) = await StartAsync(o => o.HandleUnexpectedExceptions = true);
        await using var _app = app;

        using var response = await app.Client.GetAsync("/fault/timeout");
        await AssertNoSecretAsync(response);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
    }

    [Fact]
    public async Task UnexpectedException_ABadHttpRequestExceptionKeepsItsOwnStatus()
    {
        var (app, logs, observed) = await StartAsync(o => o.HandleUnexpectedExceptions = true);
        await using var _app = app;

        using var response = await app.Client.GetAsync("/fault/bad-request");
        await AssertNoSecretAsync(response);
        var body = await TestApp.ReadProblemAsync(response);

        Assert.Equal(413, (int)response.StatusCode);
        Assert.Equal(GenericMembers, body.EnumerateObject().Select(p => p.Name));
        // A 4xx is the client's error: logged at the validation-failure level, not at Error.
        Assert.Equal(LogLevel.Information, Assert.Single(logs.Entries, e => e.Exception is BadHttpRequestException).Level);
    }

    [Fact]
    public async Task UnexpectedException_WithNoWriterForTheClient_AnswersTheStatusWithAnEmptyBody()
    {
        var (app, logs, observed) = await StartAsync(o => { o.HandleUnexpectedExceptions = true; o.TraceIdResponseHeader = "X-Trace-Id"; },
            s => s.AddResultFailureObserver<AuditObserver>());
        await using var _app = app;
        using var request = new HttpRequestMessage(HttpMethod.Get, "/fault");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/html"));

        using var response = await app.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("", await AssertNoSecretAsync(response));
        Assert.Matches("^[0-9a-f]{32}$", response.Headers.GetValues("X-Trace-Id").Single());
        Assert.Single(observed.Calls);
        Assert.Equal(HandlerCategory, Assert.Single(logs.Entries, e => e.Exception is InvalidOperationException).Category);
    }

    [Fact]
    public async Task OptionsOff_ANonResultExceptionKeepsTheFrameworks500_AndIsNotObserved()
    {
        var (app, logs, observed) = await StartAsync(services: s => s.AddResultFailureObserver<AuditObserver>());
        await using var _app = app;

        using var response = await app.Client.GetAsync("/fault");
        await AssertNoSecretAsync(response);
        var body = await TestApp.ReadProblemAsync(response);

        // The framework's own body, pinned: no instance, no requestId, the traceparent as traceId.
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(["type", "title", "status", "traceId", "exceptionSeen"], body.EnumerateObject().Select(p => p.Name));
        Assert.Equal("https://tools.ietf.org/html/rfc9110#section-15.6.1", body.GetProperty("type").GetString());
        Assert.Equal("Internal Server Error", body.GetProperty("title").GetString());
        Assert.Matches("^00-[0-9a-f]{32}-[0-9a-f]{16}-0[0-3]$", body.GetProperty("traceId").GetString());
        Assert.Empty(observed.Calls);
        Assert.Equal(1, app.ExceptionHandlerInvocations);
        // The middleware, not the handler, logs it.
        var logged = Assert.Single(logs.Entries, e => e.Exception is InvalidOperationException);
        Assert.Equal("Microsoft.AspNetCore.Diagnostics.ExceptionHandlerMiddleware", logged.Category);
        Assert.Equal(LogLevel.Error, logged.Level);
    }

    [Fact]
    public async Task MapException_AnswersTheMappedStatusWithTheGenericBody_EvenWithUnexpectedExceptionsOff()
    {
        var (app, logs, observed) = await StartAsync(o => o.MapException<ApplicationException>(400),
            s => s.AddResultFailureObserver<AuditObserver>());
        await using var _app = app;

        using var response = await app.Client.GetAsync("/fault/application");
        await AssertNoSecretAsync(response);
        var body = await TestApp.ReadProblemAsync(response);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(GenericMembers, body.EnumerateObject().Select(p => p.Name));
        Assert.Equal("https://tools.ietf.org/html/rfc9110#section-15.5.1", body.GetProperty("type").GetString());
        Assert.Equal("Bad Request", body.GetProperty("title").GetString());
        Assert.Equal("GET /fault/application", body.GetProperty("instance").GetString());
        Assert.Equal(ResultFailureKind.MappedException, Assert.Single(observed.Calls).Kind);
        var logged = Assert.Single(logs.Entries, e => e.Exception is ApplicationException);
        Assert.Equal((HandlerCategory, LogLevel.Information), (logged.Category, logged.Level));

        // An unmapped exception is still the framework's.
        using var fault = await app.Client.GetAsync("/fault");
        Assert.False((await TestApp.ReadProblemAsync(fault)).TryGetProperty("requestId", out _));
    }

    [Theory]
    [InlineData("/fault/argument-null", 422)]
    [InlineData("/fault", 503)]
    [InlineData("/fail/thrown", 400)]
    public async Task MapException_TheMostDerivedMappedTypeWins_AndAResultExceptionKeepsItsKeysStatus(string path, int status)
    {
        var (app, _, observed) = await StartAsync(o => o.MapException<ArgumentException>(422).MapException<Exception>(503));
        await using var _app = app;

        using var response = await app.Client.GetAsync(path);
        var body = await TestApp.ReadProblemAsync(response);

        Assert.Equal(status, (int)response.StatusCode);
        Assert.Equal(path == "/fail/thrown", body.TryGetProperty("validation", out _));
    }

    [Theory]
    [InlineData(true, "application/json")]
    [InlineData(true, "text/html")]
    [InlineData(false, "application/json")]
    [InlineData(false, "text/html")]
    public async Task InDevelopment_NoAnswerCarriesTheMessage(bool handleUnexpected, string accept)
    {
        // WebApplication puts the developer page outside UseExceptionHandler in Development. The middleware answers a
        // 500 itself even when no writer accepts the client, so the page never sees the exception, with or without the option.
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddResultProblemDetails(o => o.HandleUnexpectedExceptions = handleUnexpected);
        await using var app = builder.Build();
        app.UseExceptionHandler();
        app.MapGet("/fault", IResult () => throw new InvalidOperationException(Secret));
        await app.StartAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/fault");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));

        using var response = await app.GetTestClient().SendAsync(request);
        var text = await AssertNoSecretAsync(response);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(handleUnexpected && accept == "application/json", text.Contains("\"requestId\"", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ClientAbort_IsNotAnswered_WhateverIsMapped()
    {
        var options = new ResultProblemDetailsOptions { HandleUnexpectedExceptions = true }.MapException<OperationCanceledException>(400);
        var sink = new CapturingProblemDetailsService();
        var handler = new ResultExceptionHandler(sink, new KeyResultMessageTranslator(), Options.Create(options),
            NullLogger<ResultExceptionHandler>.Instance);
        using var aborted = new CancellationTokenSource();
        await aborted.CancelAsync();
        var context = new DefaultHttpContext { RequestAborted = aborted.Token };

        Assert.False(await handler.TryHandleAsync(context, new OperationCanceledException(aborted.Token), aborted.Token));
        Assert.False(await handler.TryHandleAsync(context, new IOException("reset"), aborted.Token));
        Assert.Null(sink.Captured);
        Assert.Equal(200, context.Response.StatusCode);
    }

    [Fact]
    public void TryResolveExceptionStatus_WalksFromTheRuntimeTypeToTheMostDerivedMappedType()
    {
        var options = new ResultProblemDetailsOptions().MapException<Exception>(500).MapException<ArgumentException>(422);
        options.MapException<ArgumentException>(400);

        Assert.True(options.TryResolveExceptionStatus(new ArgumentOutOfRangeException(), out var derived));
        Assert.Equal(400, derived);
        Assert.True(options.TryResolveExceptionStatus(new InvalidOperationException(), out var root));
        Assert.Equal(500, root);
        Assert.False(new ResultProblemDetailsOptions().TryResolveExceptionStatus(new InvalidOperationException(), out _));
    }

    [Theory]
    [InlineData(99)]
    [InlineData(1000)]
    public void MapException_RejectsAStatusNoResponseCanCarry(int status) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new ResultProblemDetailsOptions().MapException<ApplicationException>(status));

    [Fact]
    public void Defaults_LeaveEveryOtherExceptionToTheFramework()
    {
        var options = new ResultProblemDetailsOptions();

        Assert.False(options.HandleUnexpectedExceptions);
        Assert.Equal(500, options.UnexpectedExceptionStatus);
        Assert.Equal(LogLevel.Error, options.UnexpectedExceptionLogLevel);
    }
}
