using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using JV.ResultUtilities;
using JV.ResultUtilities.AspNetCore;
using JV.ResultUtilities.Extensions;
using JV.ResultUtilities.Validation;
using JV.ResultUtilities.ValidationMessage;

// Starts a minimal API app on a loopback port, sends one request per answer path and checks status, body and,
// where a key declares them, headers.
// The process exits 1 when any check fails; under Native AOT that is what a missing JSON type looks like.

var builder = WebApplication.CreateSlimBuilder(args);
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Logging.SetMinimumLevel(LogLevel.None);
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.TypeInfoResolverChain.Insert(0, AppJson.Default));
builder.Services.AddResultProblemDetails(o =>
{
    o.HandleUnexpectedExceptions = true;
    o.MapException<ApplicationException>(400);
});
builder.Services.AddResultValidator<CreateOrderValidator>();
builder.Services.AddResultProblemDetailsEnricher<TenantEnricher>();
builder.Services.AddSingleton<FailureLog>();
builder.Services.AddResultFailureObserver<AuditObserver>();
builder.Services.AddOpenApi();
builder.Services.AddResultProblemDetailsOpenApi();

await using var app = builder.Build();
app.UseExceptionHandler();
app.MapOpenApi();
Orders.Map(app);
await app.StartAsync();

using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
var failures = await Checks.RunAsync(client);
failures += Checks.Observed(app.Services.GetRequiredService<FailureLog>());
await app.StopAsync();

Console.WriteLine(failures == 0 ? "OK: every HTTP check passed" : $"FAILED: {failures} check(s)");
return failures == 0 ? 0 : 1;

internal sealed record CreateOrder(string Name, int Quantity);

/// <summary>Registered in the app's JSON context, so it serializes as a parameter value.</summary>
internal enum OrderState { Open, Shipped }

/// <summary>Not in any JSON context: under Native AOT a parameter of this type cannot be written.</summary>
internal enum Priority { Low, High }

internal static class OrderKeys
{
    public static readonly ValidationKeyDefinition NameRequired = ValidationKeyDefinition.Create("Order.NameRequired");

    public static readonly ValidationKeyDefinition QuantityTooHigh = ValidationKeyDefinition.Create("Order.QuantityTooHigh",
        new ValidationParameter("Quantity", ParameterType.Integer));

    public static readonly ValidationKeyDefinition NotFound = ValidationKeyDefinition.Create("Order.NotFound",
        new ValidationParameter("Id", ParameterType.Guid)).WithHttpStatus(404);

    // One parameter of every ParameterType the library's JSON context covers.
    public static readonly ValidationKeyDefinition Locked = ValidationKeyDefinition.Create("Order.Locked",
        new ValidationParameter("Count", ParameterType.Integer),
        new ValidationParameter("Price", ParameterType.Decimal),
        new ValidationParameter("Since", ParameterType.DateTime),
        new ValidationParameter("At", ParameterType.TimeOnly),
        new ValidationParameter("Until", ParameterType.DateOnly),
        new ValidationParameter("Permanent", ParameterType.Boolean),
        new ValidationParameter("Ref", ParameterType.Uri),
        new ValidationParameter("For", ParameterType.TimeSpan)).WithHttpStatus(423);

    public static readonly ValidationKeyDefinition InState = ValidationKeyDefinition.Create("Order.InState",
        new ValidationParameter("State", ParameterType.Enum));

    public static readonly ValidationKeyDefinition LineInvalid = ValidationKeyDefinition.Create("Order.LineInvalid",
        new ValidationParameter("Path", ParameterType.String)).WithFieldParameter("Path");

    public static readonly ValidationKeyDefinition RateLimited = ValidationKeyDefinition.Create("Order.RateLimited")
        .WithHttpStatus(429).WithRetryAfter(TimeSpan.FromSeconds(30)).WithProblemCode("rate_limited")
        .WithResponseHeader("X-RateLimit-Policy", m => m.TranslationKey);

    public static readonly ValidationKeyDefinition CouponRejected = ValidationKeyDefinition.Create("Order.CouponRejected",
        new ValidationParameter("Code", ParameterType.String)).WithFieldParameter("Code").WithSensitiveParameter("Code");
}

/// <summary>Registered in the app's JSON context, so it serializes as a problem extension.</summary>
internal sealed record Readiness(string Database, string Search);

/// <summary>Activated from DI under Native AOT; adds a member to every handled failure.</summary>
internal sealed class TenantEnricher : IResultProblemDetailsEnricher
{
    public ValueTask EnrichAsync(ResultProblemEnrichmentContext context, CancellationToken cancellationToken)
    {
        context.ProblemDetails.Extensions["tenant"] = "acme";
        return ValueTask.CompletedTask;
    }
}

/// <summary>Where <see cref="AuditObserver"/> writes, one line per answered failure.</summary>
internal sealed class FailureLog
{
    public System.Collections.Concurrent.ConcurrentQueue<string> Lines { get; } = new();
}

/// <summary>Activated from DI, scoped, under Native AOT; records every answered failure.</summary>
internal sealed class AuditObserver(FailureLog log) : IResultFailureObserver
{
    public ValueTask OnFailureAsync(ResultFailureContext context, CancellationToken cancellationToken)
    {
        log.Lines.Enqueue($"{context.Kind} {context.HttpContext.Request.Path} {context.ProblemDetails.Status}");
        return ValueTask.CompletedTask;
    }
}

internal sealed class CreateOrderValidator : AbstractValidator<CreateOrder>
{
    public CreateOrderValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage(OrderKeys.NameRequired);
        RuleFor(x => x.Quantity).Must(q => q <= 10).WithMessage(OrderKeys.QuantityTooHigh, x => x.Quantity);
    }
}

internal static class Orders
{
    public static readonly object?[] LockedValues =
    [
        42L, 9.5m, new DateTime(2026, 12, 8, 10, 0, 0, DateTimeKind.Utc), new TimeOnly(10, 30), new DateOnly(2026, 12, 31),
        true, new Uri("https://example.com/orders/1"), TimeSpan.FromHours(2),
    ];

    public static void Map(WebApplication app)
    {
        app.MapPost("/orders", (CreateOrder order) => TypedResults.Ok(order.Name)).WithResultValidation();
        app.MapGet("/orders/{id:guid}", (Guid id) => Result.Error(OrderKeys.NotFound, id).ToProblemResult());
        app.MapGet("/orders/locked", IResult () =>
        {
            Result.Error(OrderKeys.Locked, LockedValues).ThrowIfFailure();
            return TypedResults.Ok();
        });
        app.MapGet("/orders/state", () => Result.Error(OrderKeys.InState, OrderState.Shipped).ToProblemResult());
        app.MapGet("/orders/priority", () => Result.Error(OrderKeys.InState, Priority.High).ToProblemResult());
        app.MapGet("/orders/{id:guid}/gone", (Guid id, HttpContext context, IResultProblemDetailsFactory factory) =>
            TypedResults.Problem(factory.Create(context, Result.Error(OrderKeys.NotFound, id), statusCode: 410)));
        app.MapGet("/orders/lines", () => Result.Create([
            ValidationMessage.Create(OrderKeys.LineInvalid, "lines[0]"),
            ValidationMessage.Create(OrderKeys.LineInvalid, "lines[3]").AtField("lines[3].sku"),
        ]).ToProblemResult());
        app.MapGet("/orders/limited", IResult () =>
        {
            var readiness = new Readiness("ok", "starting");
            Result.Error(OrderKeys.RateLimited).ThrowIfFailure(new { readiness });
            return TypedResults.Ok();
        });
        app.MapGet("/orders/limited/returned", () => Result.Error(OrderKeys.RateLimited).ToProblemResult());
        app.MapGet("/orders/fault", IResult () => throw new InvalidOperationException("secret connection string"));
        app.MapGet("/orders/rejected", IResult () => throw new ApplicationException("secret rule"));
        app.MapGet("/orders/{id:guid}/archived", (Guid id) => TypedResults.Ok(id)).Produces(404);
        app.MapGet("/orders/draft", () => TypedResults.Ok(Result.Ok(new CreateOrder("Lamp", 2))));
        app.MapGet("/orders/draft/failed", () => TypedResults.Ok(Result.Error<CreateOrder>(OrderKeys.NameRequired)));
        app.MapGet("/orders/draft/coupon", () => TypedResults.Ok(Result.Error<CreateOrder>(OrderKeys.CouponRejected, new object?[] { "secret-coupon" })));
    }
}

internal static class Checks
{
    public static async Task<int> RunAsync(HttpClient client)
    {
        var failures = 0;
        failures += await ExpectProblem(client, "WithResultValidation: invalid POST", Post("/orders", """{"name":"","quantity":12}"""),
            400, b => Keys(b) == "Order.NameRequired,Order.QuantityTooHigh" && Errors(b) == "Name,Quantity"
                      && Parameter(b, 1, "Quantity") == "12");
        failures += await ExpectStatus(client, "WithResultValidation: valid POST", Post("/orders", """{"name":"Lamp","quantity":2}"""), 200);
        failures += await ExpectProblem(client, "ToProblemResult: 404", Get($"/orders/{Guid.Empty}"),
            404, b => Keys(b) == "Order.NotFound" && Parameter(b, 0, "Id") == "\"00000000-0000-0000-0000-000000000000\"");
        failures += await ExpectProblem(client, "thrown ResultException: 423, every covered parameter type", Get("/orders/locked"),
            423, b => Keys(b) == "Order.Locked" && Parameter(b, 0, "Until") == "\"2026-12-31\"" && Parameter(b, 0, "For") == "\"02:00:00\"");
        failures += await ExpectProblem(client, "ToProblemResult: enum in the app's JSON context", Get("/orders/state"),
            400, b => Parameter(b, 0, "State") == "1");
        failures += await ExpectStatus(client, "ToProblemResult: enum in no JSON context answers 500", Get("/orders/priority"), 500);
        failures += await ExpectProblem(client, "IResultProblemDetailsFactory: status override 410", Get($"/orders/{Guid.Empty}/gone"),
            410, b => Keys(b) == "Order.NotFound" && b.GetProperty("title").GetString() == "Gone");
        failures += await ExpectProblem(client, "per-message field: field parameter and AtField", Get("/orders/lines"),
            400, b => Errors(b) == "lines[0],lines[3].sku" && b.GetProperty("validation")[1].GetProperty("field").GetString() == "lines[3].sku");
        failures += await ExpectProblem(client, "thrown with extensions: code, Retry-After, header, extension, enricher", Get("/orders/limited"),
            429, b => Limited(b) && b.GetProperty("readiness").GetProperty("search").GetString() == "starting", LimitedHeaders);
        failures += await ExpectProblem(client, "ToProblemResult: code, Retry-After, header, enricher", Get("/orders/limited/returned"),
            429, Limited, LimitedHeaders);
        failures += await ExpectProblem(client, "HandleUnexpectedExceptions: generic 500, no message", Get("/orders/fault"),
            500, b => Generic(b, "Internal Server Error"));
        failures += await ExpectProblem(client, "MapException<ApplicationException>(400): generic 400, no message", Get("/orders/rejected"),
            400, b => Generic(b, "Bad Request"));
        failures += await ExpectOpenApi(client);
        failures += await ExpectJson(client, "successful Result<T> as a JSON body", Get("/orders/draft"),
            """{"value":{"name":"Lamp","quantity":2},"isSuccessful":true,"isFailure":false,"validationMessages":[],"keys":[]}""");
        failures += await ExpectJson(client, "failed Result<T> as a JSON body", Get("/orders/draft/failed"),
            """{"value":null,"isSuccessful":false,"isFailure":true,"validationMessages":[{"translationKey":"Order.NameRequired",""");
        failures += await ExpectJson(client, "failed Result<T> as a JSON body: sensitive parameter redacted", Get("/orders/draft/coupon"),
            t => !t.Contains("secret", StringComparison.Ordinal)
                 && t.Contains(""""parameters":["***"],"""", StringComparison.Ordinal)
                 && t.Contains(""""rawParameters":["***"],"namedParameters":{"Code":"***"},"field":"***"}"""", StringComparison.Ordinal));
        return failures;
    }

    /// <summary>Checks the observer saw the unexpected and the mapped exception, each once.</summary>
    public static int Observed(FailureLog log)
    {
        var lines = log.Lines.ToArray();
        var passed = lines.Count(l => l == "UnexpectedException /orders/fault 500") == 1
                     && lines.Count(l => l == "MappedException /orders/rejected 400") == 1
                     && lines.Contains("ResultFailure /orders/limited/returned 429");
        return Report("IResultFailureObserver: every answered failure", passed, string.Join(" | ", lines));
    }

    // The members a Result problem has, minus the validation ones, and nothing taken from the exception.
    private static bool Generic(JsonElement body, string title) =>
        string.Join(",", body.EnumerateObject().Select(p => p.Name)) == "type,title,status,instance,traceId,requestId"
        && body.GetProperty("title").GetString() == title
        && !body.GetRawText().Contains("secret", StringComparison.Ordinal);

    // AddResultProblemDetailsOpenApi under Native AOT: the schema is generated and the 404 references it.
    private static async Task<int> ExpectOpenApi(HttpClient client)
    {
        var text = await client.GetStringAsync("/openapi/v1.json");
        using var document = JsonDocument.Parse(text);
        var root = document.RootElement;
        var notFound = root.GetProperty("paths").GetProperty("/orders/{id}/archived").GetProperty("get")
            .GetProperty("responses").GetProperty("404").GetProperty("content").GetProperty("application/problem+json")
            .GetProperty("schema").GetProperty("$ref").GetString();
        var schema = root.GetProperty("components").GetProperty("schemas").GetProperty("ResultProblemDetails").GetProperty("properties");
        var members = string.Join(",", schema.EnumerateObject().Select(p => p.Name));
        var passed = notFound == "#/components/schemas/ResultProblemDetails"
                     && members == "type,title,status,detail,instance,traceId,requestId,errors,validation,code";
        return Report("AddResultProblemDetailsOpenApi: 404 documents ResultProblemDetails", passed, $"{notFound} {{{members}}}");
    }

    /// <summary>Expects 200 with a body that starts with <paramref name="expectedStart"/>.</summary>
    private static Task<int> ExpectJson(HttpClient client, string label, HttpRequestMessage request, string expectedStart) =>
        ExpectJson(client, label, request, t => t.StartsWith(expectedStart, StringComparison.Ordinal));

    /// <summary>Expects 200 with a body that <paramref name="expected"/> accepts.</summary>
    private static async Task<int> ExpectJson(HttpClient client, string label, HttpRequestMessage request, Func<string, bool> expected)
    {
        using var response = await client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        var passed = response.StatusCode == System.Net.HttpStatusCode.OK && expected(text);
        return Report(label, passed, $"{(int)response.StatusCode} {text}");
    }

    private static HttpRequestMessage Get(string path) => new(HttpMethod.Get, path);

    private static HttpRequestMessage Post(string path, string json) =>
        new(HttpMethod.Post, path) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static async Task<int> ExpectStatus(HttpClient client, string label, HttpRequestMessage request, int status)
    {
        using var response = await client.SendAsync(request);
        return Report(label, (int)response.StatusCode == status, $"{(int)response.StatusCode} (expected {status})");
    }

    private static async Task<int> ExpectProblem(
        HttpClient client, string label, HttpRequestMessage request, int status, Func<JsonElement, bool> bodyMatches,
        Func<HttpResponseMessage, bool>? headersMatch = null)
    {
        using var response = await client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        var contentType = response.Content.Headers.ContentType?.MediaType;
        var passed = (int)response.StatusCode == status && contentType == "application/problem+json" && BodyMatches(text, bodyMatches)
                     && (headersMatch?.Invoke(response) ?? true);
        var headers = headersMatch is null ? "" : $"Retry-After: {response.Headers.RetryAfter} X-RateLimit-Policy: {string.Join(",", response.Headers.TryGetValues("X-RateLimit-Policy", out var v) ? v : [])} ";
        return Report(label, passed, $"{(int)response.StatusCode} {contentType} {headers}{text}");
    }

    private static bool Limited(JsonElement body) =>
        body.GetProperty("code").GetString() == "rate_limited"
        && body.GetProperty("validation")[0].GetProperty("code").GetString() == "rate_limited"
        && body.GetProperty("tenant").GetString() == "acme";

    private static bool LimitedHeaders(HttpResponseMessage response) =>
        response.Headers.RetryAfter?.Delta == TimeSpan.FromSeconds(30)
        && response.Headers.TryGetValues("X-RateLimit-Policy", out var policy) && policy.Single() == "Order.RateLimited";

    private static bool BodyMatches(string text, Func<JsonElement, bool> bodyMatches)
    {
        using var document = JsonDocument.Parse(text);
        return document.RootElement.GetProperty("status").GetInt32() > 0 && bodyMatches(document.RootElement);
    }

    private static int Report(string label, bool passed, string detail)
    {
        Console.WriteLine($"{(passed ? "PASS" : "FAIL")} {label}: {detail}");
        return passed ? 0 : 1;
    }

    private static string Keys(JsonElement body) =>
        string.Join(",", body.GetProperty("validation").EnumerateArray().Select(e => e.GetProperty("key").GetString()));

    private static string Errors(JsonElement body) =>
        string.Join(",", body.GetProperty("errors").EnumerateObject().Select(p => p.Name));

    private static string Parameter(JsonElement body, int entry, string name) =>
        body.GetProperty("validation")[entry].GetProperty("parameters").GetProperty(name).GetRawText();
}

[JsonSerializable(typeof(CreateOrder))]
[JsonSerializable(typeof(OrderState))]
[JsonSerializable(typeof(Readiness))]
[JsonSerializable(typeof(Result<CreateOrder>))]
internal sealed partial class AppJson : JsonSerializerContext;
