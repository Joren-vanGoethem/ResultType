using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using JV.ResultUtilities;
using JV.ResultUtilities.AspNetCore;
using JV.ResultUtilities.Extensions;
using JV.ResultUtilities.Validation;
using JV.ResultUtilities.ValidationMessage;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace AspNetCoreTests;

internal static class LimitKeys
{
    public static readonly ValidationKeyDefinition RateLimited = ValidationKeyDefinition.Create("Api.RateLimited")
        .WithHttpStatusCode((HttpStatusCode)429)
        .WithRetryAfter(TimeSpan.FromSeconds(30))
        .WithProblemCode("rate_limited");

    public static readonly ValidationKeyDefinition NotFound = ValidationKeyDefinition.Create("Order.NotFound")
        .WithHttpStatusCode(HttpStatusCode.NotFound).WithProblemCode("not_found").WithResponseHeader("X-Decided-By", "not-found");

    public static readonly ValidationKeyDefinition Shipped = ValidationKeyDefinition.Create("Order.Shipped")
        .WithHttpStatusCode(HttpStatusCode.Conflict).WithProblemCode("already_shipped").WithResponseHeader("X-Decided-By", "shipped");

    public static readonly ValidationKeyDefinition NameRequired = ValidationKeyDefinition.Create("Order.NameRequired")
        .WithResponseHeader("X-Only-On-Name", "yes");

    public static readonly ValidationKeyDefinition NotReady = ValidationKeyDefinition.Create("Api.NotReady")
        .WithHttpStatusCode(HttpStatusCode.ServiceUnavailable).WithProblemCode("not_ready");
}

public sealed record LimitedThing(string Name);

/// <summary>Rejects every <see cref="LimitedThing"/> with the rate-limited key, to reach <c>WithResultValidation()</c>.</summary>
internal sealed class LimitedThingValidator : AbstractValidator<LimitedThing>
{
    public LimitedThingValidator() => RuleFor(x => x.Name).Must(_ => false).WithMessage(LimitKeys.RateLimited);
}

[ApiController]
[Route("limited-things")]
public sealed class LimitedThingsController : ControllerBase
{
    [HttpGet]
    public IActionResult Get(int? status) => this.ResultProblem(Result.Error(LimitKeys.RateLimited), status);

    [HttpGet("mixed")]
    public IActionResult Mixed(int? status) => this.ResultProblem(
        Result.Create([ValidationMessage.Create(LimitKeys.NameRequired), ValidationMessage.Create(LimitKeys.Shipped)]), status);
}

/// <summary>A scoped dependency an enricher takes, as one reading the tenant from a DbContext would.</summary>
internal sealed class TenantSource
{
    public string Tenant => "acme";
}

/// <summary>Records every call, in order, across enrichers.</summary>
internal sealed class EnricherCalls
{
    public List<(string Enricher, string Path, bool Thrown, string? Selected)> Calls { get; } = [];
}

/// <summary>A scoped enricher with a scoped dependency.</summary>
internal sealed class TenantEnricher(TenantSource tenant, EnricherCalls calls) : IResultProblemDetailsEnricher
{
    public ValueTask EnrichAsync(ResultProblemEnrichmentContext context, CancellationToken cancellationToken)
    {
        calls.Calls.Add((nameof(TenantEnricher), context.HttpContext.Request.Path, context.Exception is not null,
            context.SelectedMessage?.TranslationKey));
        context.ProblemDetails.Extensions["tenant"] = tenant.Tenant;
        return ValueTask.CompletedTask;
    }
}

/// <summary>Runs after <see cref="TenantEnricher"/> and sees what it wrote; overrides a declared header.</summary>
internal sealed class SecondEnricher(EnricherCalls calls) : IResultProblemDetailsEnricher
{
    public async ValueTask EnrichAsync(ResultProblemEnrichmentContext context, CancellationToken cancellationToken)
    {
        await Task.Yield();
        calls.Calls.Add((nameof(SecondEnricher), context.HttpContext.Request.Path, context.Exception is not null, null));
        context.ProblemDetails.Extensions["sawTenant"] = context.ProblemDetails.Extensions.ContainsKey("tenant");
        if (context.HttpContext.Request.Query.ContainsKey("override"))
            context.HttpContext.Response.Headers.RetryAfter = "60";
    }
}

/// <summary>
/// Issue #43 through the real pipeline: a key's problem code and declared headers reach the response on every answer
/// path, a thrown failure's extensions reach the body, and every registered enricher runs once per handled failure.
/// </summary>
public class ProblemCodeHeadersExtensionsTests
{
    private static Task<TestApp> StartAsync(Action<IServiceCollection>? services = null, Action<ResultProblemDetailsOptions>? options = null) =>
        TestApp.StartAsync(
            s =>
            {
                s.AddControllers().AddApplicationPart(typeof(TestApp).Assembly);
                s.AddResultValidator<LimitedThingValidator>();
                s.Configure<ResultProblemDetailsOptions>(o => options?.Invoke(o));
                services?.Invoke(s);
            },
            Map);

    private static void Map(WebApplication app)
    {
        app.MapControllers();
        app.MapGet("/limited/thrown", IResult () => { Result.Error(LimitKeys.RateLimited).ThrowIfFailure(); return TypedResults.Ok(); });
        app.MapGet("/limited/returned", () => Result.Error(LimitKeys.RateLimited).ToProblemResult());
        app.MapPost("/limited/validated", (LimitedThing thing) => TypedResults.Ok(thing.Name)).WithResultValidation();
        app.MapGet("/orders/{keys}", IResult (string keys) => { Failure(keys).ThrowIfFailure(); return TypedResults.Ok(); });
        app.MapGet("/ready", IResult () =>
        {
            var readiness = new { database = "ok", search = "starting" };
            Result.Error(LimitKeys.NotReady).ThrowIfFailure(new { readiness });
            return TypedResults.Ok();
        });
        app.MapGet("/ready/with", IResult () =>
            throw Result.Error(LimitKeys.NotReady).ToException().WithExtension("retryable", true).WithExtension("tenant", "from-exception"));
        app.MapGet("/quota/{limit:int}", (int limit) => Result.Error(Quota, limit).ToProblemResult());
    }

    private static readonly ValidationKeyDefinition Quota = ValidationKeyDefinition.Create("Api.QuotaExceeded").WithIntParameter("limit")
        .WithHttpStatusCode((HttpStatusCode)429).WithResponseHeader("X-RateLimit-Limit", m => m.NamedParameters["limit"]!.ToString()!);

    private static Result Failure(string keys) => Result.Create(keys.Split(',').Select(k => k switch
    {
        "notfound" => ValidationMessage.Create(LimitKeys.NotFound),
        "notfound1" => ValidationMessage.Create(LimitKeys.NotFound.WithHttpStatusPriority(1)),
        "shipped" => ValidationMessage.Create(LimitKeys.Shipped),
        "name" => ValidationMessage.Create(LimitKeys.NameRequired),
        _ => throw new ArgumentOutOfRangeException(nameof(keys), k, null),
    }).ToArray());

    private static Task<HttpResponseMessage> SendAsync(TestApp app, string path, string? accept = null)
    {
        var request = path == "/limited/validated"
            ? new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(new LimitedThing("x")) }
            : new HttpRequestMessage(HttpMethod.Get, path);
        if (accept != null) request.Headers.Accept.ParseAdd(accept);
        return app.Client.SendAsync(request);
    }

    private static string? Code(JsonElement body) => body.TryGetProperty("code", out var code) ? code.GetString() : null;

    private static string?[] EntryCodes(JsonElement body) => body.GetProperty("validation").EnumerateArray()
        .Select(e => e.TryGetProperty("code", out var code) ? code.GetString() : null).ToArray();

    private static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? string.Join(",", values) : null;

    public static TheoryData<string> AnswerPaths => new("/limited/thrown", "/limited/returned", "/limited/validated", "/limited-things");

    [Theory]
    [MemberData(nameof(AnswerPaths))]
    public async Task RateLimitedKey_Answers429_WithRetryAfter30_AndTheCode(string path)
    {
        await using var app = await StartAsync();

        var response = await SendAsync(app, path);
        var body = await TestApp.ReadProblemAsync(response);

        Assert.Equal((HttpStatusCode)429, response.StatusCode);
        Assert.Equal("30", Header(response, "Retry-After"));
        Assert.Equal(TimeSpan.FromSeconds(30), response.Headers.RetryAfter?.Delta);
        Assert.Equal("rate_limited", Code(body));
        Assert.Equal(new string?[] { "rate_limited" }, EntryCodes(body));
    }

    [Fact]
    public async Task ThrownFailure_ForAClientThatAcceptsNoJson_StillCarriesTheHeaders()
    {
        await using var app = await StartAsync();

        var response = await SendAsync(app, "/limited/thrown", "text/html");

        Assert.Equal((HttpStatusCode)429, response.StatusCode);
        Assert.Equal("30", Header(response, "Retry-After"));
        Assert.Empty(await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("notfound,shipped", 409, "already_shipped", "shipped")]
    [InlineData("shipped,notfound", 409, "already_shipped", "shipped")]
    [InlineData("notfound1,shipped", 404, "not_found", "not-found")]
    public async Task TheCodeAndTheHeaders_ComeFromTheMessageThatSelectedTheStatus(string keys, int status, string code, string decidedBy)
    {
        await using var app = await StartAsync();

        var response = await SendAsync(app, $"/orders/{keys}");
        var body = await TestApp.ReadProblemAsync(response);

        Assert.Equal(status, (int)response.StatusCode);
        Assert.Equal(code, Code(body));
        Assert.Equal(decidedBy, Header(response, "X-Decided-By"));
        Assert.Equal(2, EntryCodes(body).Length);
        Assert.Contains("not_found", EntryCodes(body));
        Assert.Contains("already_shipped", EntryCodes(body));
    }

    [Fact]
    public async Task StatusPrecedence_ChoosesTheCodeAndTheHeaders_Too()
    {
        await using var app = await StartAsync(options: o => o.StatusPrecedence(LimitKeys.NotFound));

        var response = await SendAsync(app, "/orders/notfound,shipped");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("not_found", Code(await TestApp.ReadProblemAsync(response)));
        Assert.Equal("not-found", Header(response, "X-Decided-By"));
    }

    [Fact]
    public async Task ACustomStatusSelector_TakesTheCodeFromAMessageThatAnswersTheChosenStatus()
    {
        await using var app = await StartAsync(options: o => o.StatusSelector = statuses => statuses.Min());

        var response = await SendAsync(app, "/orders/shipped,notfound");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("not_found", Code(await TestApp.ReadProblemAsync(response)));
    }

    [Fact]
    public async Task ASelectedKeyWithoutACode_LeavesTheCodeOut_AndOnlyItsHeadersAreSent()
    {
        await using var app = await StartAsync(options: o => o.StatusSelector = _ => 400);

        var response = await SendAsync(app, "/orders/name,shipped");
        var body = await TestApp.ReadProblemAsync(response);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(Code(body));
        Assert.Equal(new string?[] { null, "already_shipped" }, EntryCodes(body));
        Assert.Equal("yes", Header(response, "X-Only-On-Name"));
        Assert.Null(Header(response, "X-Decided-By"));
    }

    [Fact]
    public async Task AStatusOverride_TakesTheCodeAndHeadersFromTheMessageTheKeysSelect()
    {
        await using var app = await StartAsync();

        var response = await SendAsync(app, "/limited-things/mixed?status=422");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("already_shipped", Code(await TestApp.ReadProblemAsync(response)));
        Assert.Equal("shipped", Header(response, "X-Decided-By"));
        Assert.Null(Header(response, "X-Only-On-Name"));
    }

    [Fact]
    public async Task AComputedHeader_IsRenderedFromTheMessage()
    {
        await using var app = await StartAsync();

        var response = await SendAsync(app, "/quota/250");

        Assert.Equal("250", Header(response, "X-RateLimit-Limit"));
        Assert.Null(Code(await TestApp.ReadProblemAsync(response)));
    }

    [Fact]
    public async Task ThrowIfFailure_WithAnAnonymousObject_PutsTheExtensionInTheBody()
    {
        await using var app = await StartAsync();

        var response = await SendAsync(app, "/ready");
        var body = await TestApp.ReadProblemAsync(response);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("""{"database":"ok","search":"starting"}""", body.GetProperty("readiness").GetRawText());
        Assert.Equal("not_ready", Code(body));
    }

    [Fact]
    public async Task WithExtension_PutsEachExtensionInTheBody()
    {
        await using var app = await StartAsync();

        var body = await TestApp.ReadProblemAsync(await SendAsync(app, "/ready/with"));

        Assert.True(body.GetProperty("retryable").GetBoolean());
        Assert.Equal("from-exception", body.GetProperty("tenant").GetString());
    }

    [Fact]
    public async Task AnExtension_NeverReplacesAMemberTheFactoryWrote()
    {
        await using var app = await StartAsync(s => s.AddSingleton<IResultProblemDetailsFactory, TenantProblemDetailsFactory>());

        var body = await TestApp.ReadProblemAsync(await SendAsync(app, "/ready/with"));

        Assert.Equal("acme", body.GetProperty("tenant").GetString());
        Assert.True(body.GetProperty("retryable").GetBoolean());
    }

    public static TheoryData<string, bool> EnrichedPaths => new()
    {
        { "/limited/thrown", true },
        { "/limited/returned", false },
        { "/limited/validated", false },
        { "/limited-things", false },
    };

    private static Task<TestApp> StartEnrichedAsync(EnricherCalls calls) => StartAsync(s => s
        .AddScoped<TenantSource>()
        .AddSingleton(calls)
        .AddResultProblemDetailsEnricher<TenantEnricher>()
        .AddResultProblemDetailsEnricher<SecondEnricher>(ServiceLifetime.Singleton));

    [Theory]
    [MemberData(nameof(EnrichedPaths))]
    public async Task EveryEnricher_RunsOncePerHandledFailure_InOrder(string path, bool thrown)
    {
        var calls = new EnricherCalls();
        await using var app = await StartEnrichedAsync(calls);

        var response = await SendAsync(app, path);
        var body = await TestApp.ReadProblemAsync(response);
        await SendAsync(app, path);

        Assert.Equal("acme", body.GetProperty("tenant").GetString());
        Assert.True(body.GetProperty("sawTenant").GetBoolean());
        Assert.Equal(
            [
                (nameof(TenantEnricher), path, thrown, "Api.RateLimited"), (nameof(SecondEnricher), path, thrown, null),
                (nameof(TenantEnricher), path, thrown, "Api.RateLimited"), (nameof(SecondEnricher), path, thrown, null),
            ],
            calls.Calls);
    }

    [Fact]
    public async Task AnEnricher_RunsOnTheEmptyBodyPath_AndCanOverrideADeclaredHeader()
    {
        var calls = new EnricherCalls();
        await using var app = await StartEnrichedAsync(calls);

        var response = await SendAsync(app, "/limited/thrown?override=1", "text/html");

        Assert.Equal((HttpStatusCode)429, response.StatusCode);
        Assert.Equal("60", Header(response, "Retry-After"));
        Assert.Equal(2, calls.Calls.Count);
    }

    [Fact]
    public async Task WithoutAnEnricher_TheBodyHasNoEnricherMembers()
    {
        await using var app = await StartAsync();

        var body = await TestApp.ReadProblemAsync(await SendAsync(app, "/limited/returned"));

        Assert.False(body.TryGetProperty("tenant", out _));
    }

    [Fact]
    public void AddResultProblemDetailsEnricher_RegistersAType_Once_ScopedByDefault()
    {
        var services = new ServiceCollection()
            .AddResultProblemDetailsEnricher<TenantEnricher>()
            .AddResultProblemDetailsEnricher<TenantEnricher>();

        var descriptor = Assert.Single(services, d => d.ServiceType == typeof(IResultProblemDetailsEnricher));
        Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
        Assert.Equal(typeof(TenantEnricher), descriptor.ImplementationType);
    }

    [Fact]
    public void SelectMessage_ReturnsNull_ForNoMessages()
        => Assert.Null(new ResultProblemDetailsOptions().SelectMessage([], 400));
}
