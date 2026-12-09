# JV.ResultUtilities.AspNetCore

The ASP.NET Core bridge for [JV.ResultUtilities](https://www.nuget.org/packages/JV.ResultUtilities): one
exception handler that turns a thrown `ResultException` into an RFC 9457 problem body, with the HTTP
status coming from the failing key, structured `errors` / `validation` extensions for clients, and
request validation through `AbstractValidator<T>`.

```csharp
// Program.cs
builder.Services.AddControllers();
builder.Services.AddLocalization();   // IStringLocalizer<Messages> over Messages.resx, Messages.nl.resx, …
builder.Services.AddResultProblemDetails<StringLocalizerResultMessageTranslator<Messages>>(options =>
{
    options.MapStatus(ValidationKeys.Legacy.Locked, 423);   // for keys you do not own
});
builder.Services.AddResultValidation(typeof(Program).Assembly);

var app = builder.Build();
app.UseRequestLocalization("en", "nl");   // before UseExceptionHandler, or detail is in the default culture
app.UseExceptionHandler();
app.MapControllers();
```

```csharp
// Domain: the key says what it is over HTTP
public static readonly ValidationKeyDefinition NotFound =
    ValidationKeyDefinition.Create("User.NotFound").WithGuidParameter("id")
        .WithHttpStatusCode(HttpStatusCode.NotFound);   // core helper; WithHttpStatus(404) is the int form

// Controller: no HasError ladder
var (result, user) = await service.GetAsync(id, ct);
result.ThrowIfFailure();            // → 404 application/problem+json
return Ok(UserResponse.Map(user));
```

The body:

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.5",
  "title": "Not Found",
  "status": 404,
  "detail": "User 3f2c… was not found.",
  "instance": "GET /api/users/3f2c…",
  "traceId": "4bf92f3577b34da6a3ce929d0e0e4736", "requestId": "0HNQ…",
  "errors":     { "": ["User 3f2c… was not found."] },
  "validation": [{ "key": "User.NotFound", "field": null, "message": "…", "parameters": { "id": "3f2c…" } }]
}
```

- `errors` uses ASP.NET Core's own `ValidationProblemDetails` shape (field → messages), so a client's
  existing model-binding error path handles domain failures too.
- `validation` is lossless: stable key to branch on, field, translated message, named raw parameters.
- By default the handler answers **only** `ResultException`. Anything else returns `false` and the
  framework's default handling logs it and writes a 500 with no exception message — so this package never
  leaks one. Opt in to answering other exceptions with the same body shape, still without the message,
  through `HandleUnexpectedExceptions` and `MapException<T>()`; see
  [Unexpected exceptions](#unexpected-exceptions-handleunexpectedexceptions-and-mapexception).
- A `ResultException` is always handled, whatever the client accepts, so it never reaches an
  `ExceptionHandlingPath` such as `UseExceptionHandler("/Error")`. A client whose `Accept` header
  excludes JSON (a browser sends `Accept: text/html`) gets the key's status and an empty body with no
  `Content-Type`: no JSON it did not ask for, no 500, and no Error log from the exception middleware. To
  give such clients a body, register an `IProblemDetailsWriter` whose `CanWrite` accepts their media
  type: `services.AddSingleton<IProblemDetailsWriter, HtmlProblemDetailsWriter>()`.
- Status per message: `WithHttpStatusCode` (or the int `WithHttpStatus`) on the key, else `options.MapStatus`, else `DefaultStatusCode`
  (400). Several messages: the key listed first in `options.StatusPrecedence`, then the highest
  `WithHttpStatusPriority`, then the highest status. See [Choosing the status](#choosing-the-status).
- Validation failures are logged at `Information` (configurable). They are client errors.

`IResultMessageTranslator` is the one seam: `string Translate(ValidationMessage)`. For `.resx` files, register
the shipped `StringLocalizerResultMessageTranslator<TResource>` (see [Translation](#translation)); for any other
source, implement the interface. The fallback returns the key. `message.Parameters` is formatted with the invariant culture (`1.5`, never `1,5`). To show numbers or dates in the reader's language, format the raw values in `message.NamedParameters` with `CultureInfo.CurrentCulture`. `ValidateModelFilter` runs every registered `IValidator` against matching
action arguments before the action and throws the same `ResultException`, so request-shape and
business-rule failures share one wire shape.

The filter passes `HttpContext.RequestAborted` to each validator, so a `MustAsync` rule that takes the
token stops when the client disconnects:

```csharp
public sealed class CreateUserValidator : AbstractValidator<CreateUserRequest>
{
    public CreateUserValidator(IUserRepository users)
    {
        RuleFor(x => x.Email).MustAsync(async (email, ct) => !await users.EmailTakenAsync(email, ct));
    }
}
```

An aborted request makes validation throw `OperationCanceledException`, and the action does not run.
If you implement `IValidator` yourself, implement `ValidateObjectAsync(object, CancellationToken)`; the
token-less `ValidateObjectAsync(object)` is a default interface method that calls it.

## Minimal APIs

Minimal API endpoints never run MVC filters, so `ValidateModelFilter` does not reach them. Two
extensions give them the same validation and the same problem body, without throwing:

- `.WithResultValidation()` on an endpoint or a route group runs the registered `IValidator` for each
  handler argument whose runtime type has one, with `HttpContext.RequestAborted`. The first failure
  answers with the problem body and the handler does not run.
- `result.ToProblemResult()` turns a failed `Result` or `Result<T>` into an `IResult`
  (`ResultProblemHttpResult`) that writes the problem body. It throws `InvalidOperationException` for a
  successful result.

```csharp
builder.Services.AddLocalization();
builder.Services.AddResultProblemDetails<StringLocalizerResultMessageTranslator<Messages>>();
builder.Services.AddResultValidator<CreateUserValidator>();

var app = builder.Build();
app.UseExceptionHandler();   // still answers a ResultException thrown deeper down

var users = app.MapGroup("/users").WithResultValidation();   // or app.MapPost(…).WithResultValidation()

users.MapPost("/", (CreateUserRequest request) => TypedResults.Ok(request.Name));

users.MapGet("/{id:guid}", async (Guid id, IUserService service, CancellationToken ct) =>
{
    var result = await service.GetAsync(id, ct);
    return result.IsSuccessful ? Results.Ok(result.Value) : result.ToProblemResult();
});
```

`ResultProblemHttpResult` fits a `Results<…>` union, which also documents the response in OpenAPI:

```csharp
users.MapGet("/{id:guid}", async Task<Results<Ok<UserResponse>, ResultProblemHttpResult>> (
    Guid id, IUserService service, CancellationToken ct) =>
{
    var result = await service.GetAsync(id, ct);
    return result.IsSuccessful ? TypedResults.Ok(UserResponse.Map(result.Value)) : result.ToProblemResult();
});
```

All three paths build the body in `ResultProblemDetailsFactory`, which `AddResultProblemDetails`
registers. For a client that accepts JSON, a thrown `ResultException`, a `WithResultValidation()` failure
and a `ToProblemResult()` answer carry the same status, `type`, `title`, `detail`, `instance`, `traceId`,
`requestId`, `errors` and `validation`. Inject the factory to build the body yourself:
`factory.Create(httpContext, result.ValidationMessages)`.

The new paths differ from the thrown path in three ways:

- **Log category.** Both log the rejection at the same level with the same message, but the thrown path
  logs under `ResultExceptionHandler` and the new paths under `ResultProblemDetailsFactory`.
- **No exception.** `ProblemDetailsContext.Exception` is `null` on the new paths, so a
  `CustomizeProblemDetails` callback or an `IProblemDetailsWriter` that reads it sees no exception.
  `CustomizeProblemDetails` still runs.
- **`Accept` headers that exclude JSON.** When no problem-details writer accepts the request (for
  example `Accept: text/html`), `ToProblemResult()` and `WithResultValidation()` still write the JSON body
  with its status, as `TypedResults.Problem` does. `ResultExceptionHandler` answers with the key's status
  and an empty body instead.

Validators and registration:

- `WithResultValidation()` validates arguments in parameter order and stops at the first failure. It
  skips `null` arguments and arguments whose runtime type has no validator.
- Validator instances come from `HttpContext.RequestServices` on every request, so scoped validators and
  validators with scoped dependencies work. To learn which types have validators, each
  `WithResultValidation()` call resolves them once in a temporary scope when its first endpoint is
  built; that is the only time a validator is created outside a request. `ValidateModelFilter` on the MVC path is a singleton and still takes its validators from the
  root provider, so register validators for controllers as singletons.
- An endpoint gets the filter only when one of its handler parameters can receive a type with a
  registered validator. Other endpoints in a validated group run unfiltered.
- `ResultProblemHttpResult` resolves the factory from the request services, so `AddResultProblemDetails`
  is required.

OpenAPI:

- `WithResultValidation()` describes a `ResultProblemDetails` response with
  `ResultProblemDetailsOptions.DefaultStatusCode` (400 unless you change it) on each endpoint it filters.
  A `Results<…, ResultProblemHttpResult>` return type describes the same response.
- A key that declares its own status (`WithHttpStatus(404)`) still answers with that status, but the
  document does not list it. Add `.ProducesProblem(404)` to the endpoint so it does.
- `.ProducesProblem(404)` and `[ProducesResponseType(404)]` document the framework's plain `ProblemDetails`.
  Add the `JV.ResultUtilities.AspNetCore.OpenApi` package to document them as `ResultProblemDetails`; see
  [OpenAPI: `AddResultProblemDetailsOpenApi`](#openapi-addresultproblemdetailsopenapi).

## Registering validators: `AddResultValidator<T>()` or scanning

`AddResultValidation(params Assembly[])` scans the given assemblies, or the calling assembly when you pass none, and registers every concrete `IValidator` it finds. `AddResultValidator<TValidator>()` registers one validator you name. Both install `ValidateModelFilter` once, so you can call `AddResultValidator<T>()` for each validator.

```csharp
builder.Services.AddResultValidator<CreateUserValidator>();
builder.Services.AddResultValidator<UpdateUserValidator>();
```

The package is marked trim- and Native AOT-compatible. In a trimmed or AOT app, use `AddResultValidator<TValidator>()`: its type parameter tells the trimmer to keep the validator's constructors. `AddResultProblemDetails<TTranslator>()` keeps the translator's constructors the same way.

Do not rely on scanning under Native AOT. `AddResultValidation` finds validators with `Assembly.GetTypes()`, which the trimmer cannot follow, so it is marked `[RequiresUnreferencedCode]` and the compiler warns (IL2026) at the call site. In a Native AOT binary the scan registers **no validators** and throws no exception, with or without an explicit assembly, unless something else in the app references the validator type. With no assemblies it falls back to `Assembly.GetCallingAssembly()`, which throws `NotSupportedException` when the app publishes with `StackTraceSupport=false`. Register every validator with `AddResultValidator<TValidator>()` instead.

`ValidateModelFilter` is an MVC action filter, and ASP.NET Core MVC does not support Native AOT, so the filter only runs in apps that use MVC on the JIT. `ResultExceptionHandler`, `WithResultValidation()` and `ToProblemResult()` do not depend on MVC. They build with no trim or AOT analyzer warnings. CI publishes a minimal API app with Native AOT (`AotWebSmokeTest`) and checks over HTTP that a `WithResultValidation()` failure, a `ToProblemResult()` answer and a thrown `ResultException` each return their status and full problem body.

Under Native AOT, the problem body serializes through source-generated JSON metadata. `AddResultProblemDetails` appends the package's own `JsonSerializerContext` to the HTTP JSON options (`ConfigureHttpJsonOptions`). That context covers `errors`, `validation` and these parameter value types: `string`, `bool`, every integer type, `float`, `double`, `decimal`, `Guid`, `DateTime`, `DateTimeOffset`, `DateOnly`, `TimeOnly`, `TimeSpan` and `Uri`. It is appended, so a resolver already in the chain answers first: the reflection resolver on the JIT, or a context the app inserts with `TypeInfoResolverChain.Insert(0, …)`. Two things are left to the app:

- **Enums and other parameter types.** An enum value, a smart enum (`WithEnumParameter<TEnum>`), a custom type, or a lenient message's surplus value cannot be listed in the package's context. Add the type to the app's own context, `[JsonSerializable(typeof(OrderState))]`, and the enum is written as its number. Without that, writing the body throws `NotSupportedException` and the request answers 500.
- **Keep the resolver chain.** Insert the app's context into `TypeInfoResolverChain`. Assigning `SerializerOptions.TypeInfoResolver` after `AddResultProblemDetails` replaces the chain and drops the package's context.

## Trace id

`traceId` in a body this package writes is the 32-hex W3C trace id of the current `Activity`
(`4bf92f3577b34da6a3ce929d0e0e4736`): the value logs and trace backends index on. With no current
`Activity` it is the request id, the same value as `requestId`. Two options change that:

```csharp
builder.Services.AddResultProblemDetails(options =>
{
    options.TraceIdFormat = ResultTraceIdFormat.TraceParent;   // the full "00-<trace>-<span>-01"
    options.TraceIdResponseHeader = "X-Trace-Id";               // same value as a response header
});
```

- `TraceIdFormat` is `ResultTraceIdFormat.TraceId` (default) or `ResultTraceIdFormat.TraceParent`, the
  `traceparent` that ASP.NET Core's own problem bodies carry.
- `TraceIdResponseHeader` (default `null`) writes the same value to that header on every answer from
  `ResultExceptionHandler`, `WithResultValidation()` and `ToProblemResult()`, including the empty-body
  answer to `Accept: text/html`. Set it here rather than in a middleware: `UseExceptionHandler` clears the
  response headers before the handler runs, so a header written earlier in the pipeline is gone.
- ASP.NET Core's default `IProblemDetailsWriter` replaces `traceId` with `Activity.Current.Id` before it
  runs `CustomizeProblemDetails`. `AddResultProblemDetails` chains a step in front of your
  `CustomizeProblemDetails` that puts the package's value back. The step is added as a post-configure, so
  your callback is kept whether you set it before or after `AddResultProblemDetails`, and it runs after
  the step, free to set `traceId` itself. A callback you assign in your own `PostConfigure` registered
  after `AddResultProblemDetails` replaces the step.
- Only bodies this package builds are touched. The framework's own 500 for any other exception keeps
  its `traceparent`; with `HandleUnexpectedExceptions` the handler builds that 500 too, and it carries the
  configured form.

## Controllers: `ResultProblem`

`this.ResultProblem(result)` answers a failed result from a controller with the body a thrown
`ResultException` gets, without throwing:

```csharp
[HttpGet("{id:guid}")]
public async Task<IActionResult> Get(Guid id, CancellationToken ct)
{
    var (result, user) = await service.GetAsync(id, ct);
    if (result.IsFailure)
        return this.ResultProblem(result);                    // 404 application/problem+json, nothing thrown

    return Ok(UserResponse.Map(user));
}
```

- It returns an `ObjectResult` with the body's status. MVC writes it through its output formatters as
  `application/problem+json; charset=utf-8`. The body is byte-for-byte the one the exception handler
  writes for the same failure on the same path, including `traceId` and `requestId`.
- Like ASP.NET Core's own `ControllerBase.Problem()`, it runs `CustomizeProblemDetails` when it is created,
  with no exception in `ProblemDetailsContext.Exception`. `TraceIdResponseHeader` is written when the
  result executes.
- `this.ResultProblem(result, statusCode: 409)` answers with that status instead of the one the keys
  select; `type` and `title` follow it.
- A client whose `Accept` header excludes JSON (`Accept: text/html`) still gets the JSON body, as with
  `ToProblemResult()`. With `MvcOptions.ReturnHttpNotAcceptable = true`, MVC answers it with 406 instead.
- It throws `InvalidOperationException` for a successful result. `this.` is required: C# finds extension
  methods only on an explicit receiver.

## SignalR hubs: `ResultHubFilter`

A hub method that throws a `ResultException` reaches the client as SignalR's generic
`An unexpected error occurred invoking 'Cancel' on the server.` `AddResultHubFilter()` installs
`ResultHubFilter`, which turns it into a `HubException` with the translated messages:

```csharp
builder.Services.AddLocalization();
builder.Services.AddResultProblemDetails<StringLocalizerResultMessageTranslator<Messages>>();   // see Translation
builder.Services.AddSignalR().AddResultHubFilter();

public sealed class OrdersHub(IOrderService orders) : Hub
{
    public async Task Cancel(Guid id)
    {
        var result = await orders.CancelAsync(id);
        result.ThrowIfFailure();   // the client gets a HubException
    }
}
```

The client sees the message with SignalR's prefix:

```text
An unexpected error occurred invoking 'Cancel' on the server. HubException: Order 3f2c… is already shipped.
```

- The message is the translated messages joined with `MessageSeparator`, the same text as `detail` in the
  problem body. It uses the `IResultMessageTranslator` you register; without one it falls back to
  `KeyResultMessageTranslator`.
- `ErrorFormat` adds keys or parameters. The default, `ResultHubErrorFormat.Message`, sends the
  translated text only, so no raw parameter value reaches the client unless your translation puts it
  there:

  ```csharp
  builder.Services.AddSignalR().AddResultHubFilter(options =>
      options.ErrorFormat = ResultHubErrorFormat.KeyAndMessage);   // "Order.Shipped: Order 3f2c… is already shipped."
  ```

  `ResultHubErrorFormat.KeyWithParametersAndMessage` sends `Order.Shipped (3f2c…): Order 3f2c… is already shipped.`
  A parameter the key marks sensitive shows as `***` in the key part.
  A message whose translation is its key contributes the key part only.
- Other exceptions pass through and keep SignalR's generic message. The filter covers hub method
  invocations; a `ResultException` from `OnConnectedAsync` or from a streaming method's enumeration is
  left to SignalR.
- Calling `AddResultHubFilter()` more than once installs the filter once and applies every `configure`.

## Your own body: `IResultProblemDetailsFactory`

The exception handler, `ToProblemResult()`, `WithResultValidation()` and `ResultProblem` all build their
body with the registered `IResultProblemDetailsFactory`. `AddResultProblemDetails` registers
`ResultProblemDetailsFactory` for it. Inject the interface to build the body for any failure, with an
optional status:

```csharp
app.MapGet("/orders/{id:guid}", (Guid id, HttpContext context, IResultProblemDetailsFactory factory) =>
    TypedResults.Problem(factory.Create(context, Result.Error(OrderKeys.NotFound, id), statusCode: 410)));
```

Register your own implementation, before or after `AddResultProblemDetails`, to change the body on every
path at once. Decorate the package's factory to keep its body:

```csharp
public sealed class EnvironmentProblemDetailsFactory(ResultProblemDetailsFactory inner, IHostEnvironment environment)
    : IResultProblemDetailsFactory
{
    public ProblemDetails Create(HttpContext httpContext, ResultType failure, int? statusCode = null)
    {
        var problem = inner.Create(httpContext, failure, statusCode);
        problem.Extensions["environment"] = environment.EnvironmentName;
        return problem;
    }
}

builder.Services.AddResultProblemDetails();
builder.Services.AddSingleton<IResultProblemDetailsFactory, EnvironmentProblemDetailsFactory>();
```

- While the package's own factory is registered, the exception handler logs the rejection under
  `ResultExceptionHandler`, as before. A replacement does its own logging.
- `factory.Create(httpContext, result.ValidationMessages)` on `ResultProblemDetailsFactory` and
  `ResultExceptionHandler.Build` keep working. `Build` now goes through the registered interface too.
- `IResultProblemDetailsFactory` and `ToProblemResult()` work under Native AOT; `AotWebSmokeTest` checks a
  status override. `ResultProblem` needs MVC, which does not support Native AOT.

## Hosts without translations: `KeyWithParametersResultMessageTranslator`

The fallback translator sends the key alone, so `detail` loses the parameters. Register
`KeyWithParametersResultMessageTranslator` to send the key with its parameters instead:

```csharp
builder.Services.AddResultProblemDetails<KeyWithParametersResultMessageTranslator>();
// detail: "User.NotFound (3f2c…)"; a key without parameters stays "User.NameRequired"
```

Parameters are `message.Parameters`, formatted with the invariant culture. Every parameter value then
reaches the client in `detail`, `errors` and the hub message, as it already does in `validation`. A
parameter the key marks sensitive renders as `***` here too; see [Sensitive parameters](#sensitive-parameters).

## Choosing the status

A failure with several messages answers one status. Each message gets a status first: the one its key
declares (`WithHttpStatusCode` / `WithHttpStatus`), else `options.MapStatus`, else
`options.DefaultStatusCode`. The handler then picks with the first of these that applies:

1. `options.MessageStatusSelector`: `Func<IReadOnlyList<(ValidationMessage Message, int Status)>, int>`,
   which sees each message's key.
2. `options.StatusSelector`: `Func<IReadOnlyList<int>, int>`, which sees the statuses only.
3. The default rule: the key listed first in `options.StatusPrecedence(...)`, then the highest
   `WithHttpStatusPriority` (0 when a key declares none), then the highest status.

An explicit status (`ResultProblem(result, statusCode: 409)`, `factory.Create(context, result, statusCode: 410)`)
wins over all three.

```csharp
// Domain: "not found" decides when it is among the failures
public static readonly ValidationKeyDefinition NotFound =
    ValidationKeyDefinition.Create("Order.NotFound").WithGuidParameter("id")
        .WithHttpStatusCode(HttpStatusCode.NotFound)
        .WithHttpStatusPriority(1);

// Host: rank keys you do not own; the first listed key the failure carries wins
builder.Services.AddResultProblemDetails(options =>
{
    options.MapStatus(LegacyKeys.RateLimited, 429).MapStatus(LegacyKeys.Locked, 423);
    options.StatusPrecedence(LegacyKeys.RateLimited, LegacyKeys.Locked);
});
```

- The rule after `StatusPrecedence` is the core's `HttpStatusSelection.SelectStatus`, the one
  `result.GetHttpStatusCode()` applies. For the same failure the handler answers
  `result.GetHttpStatusCode()`, or `DefaultStatusCode` when that is `null`. The two differ only where the
  handler sees more: its own options, or a message whose key declares no status, which the core leaves
  out and the handler counts at `DefaultStatusCode`. Such a message decides the status only when it
  outranks the declared ones: its key has a priority, every declared key has a negative one, or
  `DefaultStatusCode` is above the declared winner.
- `StatusPrecedence` ranks the listed keys above every key priority. Unlisted keys keep their own
  priority below them. A second call appends; a key already listed keeps its place.
- `MessageStatusSelector` wins over `StatusSelector`. Call `HttpStatusSelection.SelectStatus(messages)`
  in it to fall back to priorities and statuses; that call does not apply `StatusPrecedence`.
- `options.SelectStatus(messages)` runs the whole choice, for a custom handler. The older
  `options.SelectStatus(statuses)` sees bare statuses, so it applies `StatusSelector` or picks the highest.

Earlier versions answered "all equal → that status; any 5xx → the highest; otherwise `DefaultStatusCode`".
A failure with a 404 and a 409 answered 400; it now answers 409, the status `result.GetHttpStatusCode()`
has always returned.

## Sensitive parameters

A key can mark a parameter sensitive in the core package, so that its value stays out of logs and of the
parameters the body echoes:

```csharp
public static readonly ValidationKeyDefinition FeedUnreachable =
    ValidationKeyDefinition.Create("Feed.Unreachable").WithUriParameter("url")
        .WithSensitiveParameter("url")          // or .WithSensitiveParameters() for every parameter
        .WithHttpStatusCode(HttpStatusCode.BadGateway);
```

Thrown through the handler with `https://admin:s3cr3t@feeds.example.com/rss` and a translator whose
template shows the URL:

```json
{
  "status": 502,
  "detail": "Feed https://admin:s3cr3t@feeds.example.com/rss could not be reached.",
  "validation": [{ "key": "Feed.Unreachable", "field": null, "message": "Feed https://admin:s3cr3t@feeds.example.com/rss could not be reached.", "parameters": { "url": "***" } }]
}
```

- `validation[].parameters` carries `***` (`ValidationParameter.RedactedValue`) for the parameter. The
  other parameters keep their raw values.
- The handler's log line names the keys only: `Request GET /feed rejected with 502: Feed.Unreachable`.
  If your host also logs the exception, for example with `ExceptionHandlerOptions.SuppressDiagnosticsCallback`,
  its message is `ValidationKey: Feed.Unreachable Parameters: ***`.
- `KeyWithParametersResultMessageTranslator` renders `Feed.Unreachable (***)`, and the hub filter's
  `KeyWithParametersAndMessage` key part does the same. Both dump every parameter without the key's
  author choosing to, so they follow the mark.
- Your `IResultMessageTranslator` still receives the real value in `message.Parameters` and
  `message.NamedParameters`, so `detail`, `errors` and `validation[].message` show it where your template
  asks for it. Leave it out of the template if the client must not see it either.
- A key that marks nothing behaves exactly as before.

## Runtime fields: `WithFieldParameter` and `AtField`

`errors` is grouped by each message's field, and `validation[].field` carries it. A key's `FieldName` is
fixed. When the field is known only at runtime, the core package attaches it to the message. Either the
key names the parameter that holds it, or the code that creates the failure attaches it:

```csharp
public static readonly ValidationKeyDefinition TagInvalid =
    ValidationKeyDefinition.Create("Tag.Invalid").WithStringParameter("path").WithFieldParameter("path");

public static readonly ValidationKeyDefinition ReferenceUnreachable =
    ValidationKeyDefinition.Create("Reference.Unreachable").WithUriParameter("url");

Result.Create([
    ValidationMessage.Create(TagInvalid, "tags[2]"),
    ValidationMessage.Create(TagInvalid, "tags[5]"),
    ValidationMessage.Create(ReferenceUnreachable, new Uri("https://a.example")).AtField("references[0].url"),
]).ThrowIfFailure();
```

```json
{
  "errors": { "tags[2]": ["Tag.Invalid"], "tags[5]": ["Tag.Invalid"], "references[0].url": ["Reference.Unreachable"] },
  "validation": [
    { "key": "Tag.Invalid", "field": "tags[2]", "message": "Tag.Invalid", "parameters": { "path": "tags[2]" } },
    { "key": "Tag.Invalid", "field": "tags[5]", "message": "Tag.Invalid", "parameters": { "path": "tags[5]" } },
    { "key": "Reference.Unreachable", "field": "references[0].url", "message": "Reference.Unreachable", "parameters": { "url": "https://a.example" } }
  ]
}
```

- The field is `message.Field`. The first of these that is set wins: the message's `AtField` field, the
  value of the key's field parameter (unless it is blank), the key's `FieldName`. A message with none goes
  under `options.UnnamedFieldKey` with `"field": null`, as before.
- `result.AtField("items[4]")` sets the field on every message of a failed `Result` or `Result<T>`.
- `options.FieldFormat = ResultFieldFormat.JsonPointer` writes RFC 6901 pointers: `tags[2]` → `/tags/2`,
  `references[0].url` → `/references/0/url`, `email` → `/email`. A field that already starts with `/`
  stays as it is, and `UnnamedFieldKey` is never converted. The default, `ResultFieldFormat.Name`, writes
  the field as given. `FieldPath.ToJsonPointer` and `FieldPath.ToName` in the core package do the conversion.
- A field parameter the key also marks sensitive shows as `***` in `errors` and `validation[].field`.
- Keys with only a static `FieldName` give the same body as before.

## Problem codes, response headers and extensions

A key declares, in the core package, a machine-readable code and the headers a response for it carries. A
thrown failure carries extra body members:

```csharp
public static readonly ValidationKeyDefinition RateLimited =
    ValidationKeyDefinition.Create("Api.RateLimited")
        .WithHttpStatusCode((HttpStatusCode)429)
        .WithRetryAfter(TimeSpan.FromSeconds(30))
        .WithProblemCode("rate_limited")
        .WithResponseHeader("X-RateLimit-Policy", "per-user");   // or m => …, computed per message

public static readonly ValidationKeyDefinition NotReady =
    ValidationKeyDefinition.Create("Api.NotReady")
        .WithHttpStatusCode(HttpStatusCode.ServiceUnavailable).WithProblemCode("not_ready");

Result.Error(RateLimited).ThrowIfFailure();                      // or .ToProblemResult(), this.ResultProblem(…)
Result.Error(NotReady).ThrowIfFailure(new { readiness });         // or throw failure.ToException().WithExtension("readiness", readiness)
```

```http
HTTP/1.1 429 Too Many Requests
Retry-After: 30
X-RateLimit-Policy: per-user
Content-Type: application/problem+json

{ "status": 429, "detail": "…", "code": "rate_limited", "errors": { … },
  "validation": [{ "key": "Api.RateLimited", "field": null, "message": "…", "parameters": {}, "code": "rate_limited" }] }
```

```json
{ "status": 503, "code": "not_ready", "validation": [ … ], "readiness": { "database": "ok", "search": "starting" } }
```

- The top-level `code` and the headers come from the message that decided the status
  (`options.SelectMessage(messages, status)`): with the default rule the `StatusPrecedence` winner, then the
  highest `WithHttpStatusPriority`, then the highest status. A custom `StatusSelector` or
  `MessageStatusSelector` picks a status; the code then comes from the best-ranked message that answers it.
  With an explicit status, `ResultProblem(result, statusCode: 422)`, it comes from the message the keys
  select. The other messages' headers are not sent.
- Each `validation` entry carries its own key's `code` (`ValidationProblemEntry.Code`). Both members are
  left out when the key declares none, so a body without codes is byte-for-byte the old one.
- `Retry-After` is delay-seconds, rounded up. Every path writes the headers: the exception handler (also on
  the empty-body answer to `Accept: text/html`), `ToProblemResult()`, `WithResultValidation()` and
  `ResultProblem`. A header set earlier in the pipeline is gone on the thrown path, because
  `UseExceptionHandler` clears the response headers; declare it on the key instead.
- The exception handler copies `ResultException.Extensions` into the body. An extension never replaces a
  member the factory wrote, and `ResultException` rejects the names the body writes itself (`type`,
  `title`, `status`, `detail`, `instance`, `traceId`, `requestId`, `errors`, `validation`, `code`) with
  `ArgumentException` where it is made, so the mistake shows at the throw site.
- Under Native AOT, add each extension value's type to the app's `JsonSerializerContext`, as for enum
  parameters. `AotWebSmokeTest` checks the code, `Retry-After`, a computed header and an extension.

## Enrichers: `IResultProblemDetailsEnricher`

For anything key metadata cannot say, register an enricher. It sees the request, the failure, the thrown
exception and the body, and can change the body, the status and the headers:

```csharp
public sealed class TenantEnricher(ITenantContext tenant) : IResultProblemDetailsEnricher
{
    public ValueTask EnrichAsync(ResultProblemEnrichmentContext context, CancellationToken cancellationToken)
    {
        context.ProblemDetails.Extensions["tenant"] = tenant.Id;
        return ValueTask.CompletedTask;
    }
}

builder.Services.AddResultProblemDetails();
builder.Services.AddResultProblemDetailsEnricher<TenantEnricher>();   // ServiceLifetime.Scoped by default
```

- Every registered enricher runs once per answered failure, in registration order: a thrown
  `ResultException`, `ToProblemResult()`, `WithResultValidation()` and `ResultProblem`. A second
  `AddResultProblemDetailsEnricher<T>()` for the same type changes nothing. An exception answered through
  `MapException<T>()` or `HandleUnexpectedExceptions` has no Result failure and runs no enricher; an
  [observer](#observing-failures-iresultfailureobserver) sees it.
- Enrichers are resolved from `HttpContext.RequestServices`, so scoped enrichers and scoped dependencies
  work.
- `ResultProblemEnrichmentContext` carries `HttpContext`, `Failure`, `Exception` (the thrown exception;
  `null` on the returned paths), `ProblemDetails` and `SelectedMessage`, the message whose code and headers
  the response carries.
- Enrichers run after the body is built and the declared headers are set, and before the status, the
  trace id header and the body are written. On the controller path they run when the result executes,
  after `CustomizeProblemDetails`, which `ResultProblem` runs when it creates the result.
- `IResultProblemDetailsFactory.Create` and `ResultExceptionHandler.Build` stay synchronous and only build
  a body: no enrichers, no headers. `Build` does add the exception's extensions.

## Unexpected exceptions: `HandleUnexpectedExceptions` and `MapException`

By default an exception that is not a `ResultException` is the framework's: its 500 has a different title, no
`instance` or `requestId`, and the `traceparent` as `traceId`. Turn on `HandleUnexpectedExceptions` to answer it
with the shape of a Result problem instead, and list exception types an API answers with a fixed status:

```csharp
builder.Services.AddResultProblemDetails(o =>
{
    o.HandleUnexpectedExceptions = true;              // default false
    o.UnexpectedExceptionStatus = 500;                // default 500
    o.UnexpectedExceptionLogLevel = LogLevel.Error;   // default Error
    o.MapException<ApplicationException>(400);        // works with HandleUnexpectedExceptions off too
});
```

`throw new InvalidOperationException("secret")` then answers:

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.6.1",
  "title": "Internal Server Error",
  "status": 500,
  "instance": "GET /api/orders",
  "traceId": "4bf92f3577b34da6a3ce929d0e0e4736",
  "requestId": "0HNQ…"
}
```

- The body never carries `detail` or anything else from the exception (ASVS 5.0.0 V16.5.1). `errors`,
  `validation` and `code` describe validation messages, so they are left out. `traceId` follows
  `TraceIdFormat`, and `TraceIdResponseHeader` is written as for a Result failure. The exception still reaches
  `ProblemDetailsContext.Exception`, so a `CustomizeProblemDetails` of your own can see it; keep its message
  out of the body there too.
- The handler logs the exception at `UnexpectedExceptionLogLevel`, under the `ResultExceptionHandler`
  category, with the method, path, exception type, status, `traceId`, `traceparent` and `requestId`.
  `UseExceptionHandler` logs nothing for an exception a handler answered, so this is the one log line. An
  exception answered with a status below 500 logs at `ValidationFailureLogLevel`.
- `MapException<TException>(status)` answers `TException` and every type derived from it with `status` and the
  same generic body. When several mapped types match, the most derived wins
  (`MapException<ArgumentException>(422).MapException<Exception>(503)` answers an `ArgumentNullException` with
  422). It applies whether or not `HandleUnexpectedExceptions` is on, because listing a type is already the
  opt-in. A `ResultException` always answers with its keys' status, whatever is mapped.
- A `BadHttpRequestException` (a request body too large, a malformed request) keeps its own status, as the
  framework gives it. `ExceptionHandlerOptions.StatusCodeSelector` does not apply to an exception the handler
  answers; list the type with `MapException<T>()` instead.
- A request the client aborted is never answered: `UseExceptionHandler` sets 499 for an
  `OperationCanceledException` or `IOException` once `RequestAborted` fires, before any handler runs, and the
  handler returns `false` for one too. An `OperationCanceledException` that is not a client abort, such as an
  `HttpClient` timeout, is a fault and answers `UnexpectedExceptionStatus`.
- As for a `ResultException`, an answered exception counts as handled whatever the client accepts: a client
  that accepts no JSON gets the status and an empty body.
- In Development, `WebApplication` puts the developer exception page outside `UseExceptionHandler`. The
  middleware answers every exception before the page sees it, with or without this option, so the page does not
  show the message either.

## Observing failures: `IResultFailureObserver`

To write an audit row, count a metric or raise an alert for every failure, register an observer:

```csharp
public sealed class AuditObserver(AuditDbContext db) : IResultFailureObserver
{
    public async ValueTask OnFailureAsync(ResultFailureContext context, CancellationToken cancellationToken)
    {
        db.Failures.Add(new FailureRow(
            context.Kind.ToString(),
            context.Exception?.GetType().FullName,              // the type, never the message
            context.ProblemDetails.Status,
            context.ProblemDetails.Extensions["traceId"] as string));
        await db.SaveChangesAsync(cancellationToken);
    }
}

builder.Services.AddResultFailureObserver<AuditObserver>();   // ServiceLifetime.Scoped by default
```

- Every registered observer runs once per answered failure, in registration order: a thrown `ResultException`,
  `ToProblemResult()`, `WithResultValidation()`, `ResultProblem`, a mapped exception and, with
  `HandleUnexpectedExceptions`, any other exception. An exception the handler leaves to the framework is not
  observed. A second `AddResultFailureObserver<T>()` for the same type changes nothing.
- Observers are resolved from `HttpContext.RequestServices`, so scoped observers and scoped dependencies such
  as a `DbContext` work.
- `ResultFailureContext` carries `HttpContext`, `Kind` (`ResultFailure`, `MappedException` or
  `UnexpectedException`), `Failure` (the failed result; `null` for an exception), `Exception` (`null` on the
  returned paths) and `ProblemDetails`.
- An observer runs after the response is written, so it sees the final body: after every enricher and after
  `CustomizeProblemDetails`. It cannot change the answer.
- The returned paths are observed too, which is why the observer takes a context rather than an `Exception`:
  whether an action throws or returns a failure is a style choice that should not decide what gets audited.
- An observer that throws is logged at `Error` under the `JV.ResultUtilities.AspNetCore.IResultFailureObserver`
  category, and the next observer still runs. The answer is already on the wire, so a failed audit write never
  turns a 400 into a 500 or aborts the response. An audit that must never be lost needs its own retry or
  outbox; the observer is not the place to reject a request.
- `ResultHubFilter` answers no HTTP request and runs no observer.

## OpenAPI: `AddResultProblemDetailsOpenApi`

The separate `JV.ResultUtilities.AspNetCore.OpenApi` package documents error responses as the body this package
writes, so generated clients can read `errors`, `validation` and `code`:

```csharp
builder.Services.AddResultProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddResultProblemDetailsOpenApi();
// …
app.MapOpenApi();
```

- Every 4xx and 5xx response without a body type (`[ProducesResponseType(404)]`, `.Produces(404)`) or with the
  plain `ProblemDetails` (`.ProducesProblem(404)`, and what MVC infers for an `[ApiController]`) is documented as
  `application/problem+json` with a `$ref` to the `ResultProblemDetails` component.
- A response that declares another type keeps it, including `HttpValidationProblemDetails`.
- It applies to every OpenAPI document, registered before or after it. For one document, call
  `options.AddOperationTransformer(new ResultProblemDetailsOperationTransformer())` in that document's `AddOpenApi`.
- The document also generates under Native AOT: `AddResultProblemDetails` adds the source-generated JSON
  metadata for `ResultProblemDetails`.
- It is a separate package because `Microsoft.AspNetCore.OpenApi` is not part of the shared framework. Apps that
  use Swashbuckle or NSwag, or no OpenAPI at all, do not take the dependency.

## Problem types: `ResultProblemTypes`

`ResultProblemTypes.For(status)` returns the `type` URI the package writes for a status. To build a problem by
hand that matches the package's, use it:

```csharp
var problem = new ProblemDetails { Status = 409, Type = ResultProblemTypes.For(409), Title = "Conflict" };
```

- It agrees with ASP.NET Core on every status the framework types (`Results.Problem`, `ControllerBase.Problem`,
  `IProblemDetailsService`): 400, 401, 403–417, 421, 422, 426 and 500–505. It also types `423 Locked`
  (`https://tools.ietf.org/html/rfc4918#section-11.3`), which the framework does not.
- Any other status, such as 429, gets `ResultProblemTypes.AboutBlank` (`about:blank`).
- Every body the package writes takes its `type` from this table, the generic bodies of
  `HandleUnexpectedExceptions` and `MapException` included.
- 422 is `https://tools.ietf.org/html/rfc4918#section-11.2`, as in the framework. Earlier versions wrote
  `https://tools.ietf.org/html/rfc9110#section-15.5.21`, and `about:blank` for 406–408, 411, 413–417, 421, 426,
  501, 502, 504 and 505.

## Translation

`StringLocalizerResultMessageTranslator<TResource>` translates through `IStringLocalizer<TResource>`. Its
package, `Microsoft.Extensions.Localization`, is part of the ASP.NET Core shared framework, so you add no
package reference. The `.resx` files next to the marker type `TResource` hold one entry per
`TranslationKey` (not `Key`), with `{0}`, `{1}`… for the parameters in declaration order.

```csharp
builder.Services.AddLocalization();
builder.Services.AddResultProblemDetails<StringLocalizerResultMessageTranslator<Messages>>();
builder.Services.Configure<StringLocalizerResultMessageTranslatorOptions>(options =>
{
    options.DefaultCulture = new CultureInfo("en");     // when there is no neutral Messages.resx
    options.FormatParametersInCurrentCulture = true;    // "1,5" for a Dutch reader instead of "1.5"
    options.PostFormat = (message, text) => $"{text} ({message.KeyDefinition.Key})";
});

var app = builder.Build();
app.UseRequestLocalization("en", "nl");
app.UseExceptionHandler();

// Messages.cs, next to Messages.en.resx and Messages.nl.resx
public sealed class Messages;
```

- **Lookup.** The current UI culture, then its parents (`nl-BE`, `nl`, the neutral `Messages.resx`), then
  `DefaultCulture`, then the translation key.
- **Parameters.** By default the placeholders get the invariant `message.Parameters` (`1.5`, `2026-12-08`).
  With `FormatParametersInCurrentCulture`, they get the raw values from `message.NamedParameters`, formatted
  with `CultureInfo.CurrentCulture`. A message without parameters returns the resource text as written, so a
  literal `{` needs no escaping there. A placeholder beyond the message's parameters throws
  `FormatException`.
- **`PostFormat`** runs on every translation found, after the placeholders are filled. It does not run when
  no resource exists and the key is returned.
- **Sensitive parameters** reach the translator with their real value, as with any translator: the text
  shows a value only where its template has a placeholder for it. `validation[].parameters`, logs and
  exception text stay redacted; see [Sensitive parameters](#sensitive-parameters).
- The translator uses no reflection of its own and builds with no trim or AOT warnings. Resources in
  satellite assemblies resolve under Native AOT.

**Call `UseRequestLocalization` before `UseExceptionHandler`.** The exception handler translates after the
rest of the pipeline has unwound. A `UseRequestLocalization` placed after it has restored the culture by
then, so `detail` comes out in the server's default culture (or `DefaultCulture`) whatever the request
asked for. `ToProblemResult()` and `WithResultValidation()` answer inside the endpoint, so they see the
request culture either way.

### Translating outside the handler

Health endpoints, hubs and controllers that add a translated hint use the same translator, with the
handler's rules, through extension methods on `IResultMessageTranslator`:

- `translator.Describe(failure)` joins the translated messages with `"; "`. It equals the `detail` that the
  handler, `ToProblemResult()`, `WithResultValidation()` and `ResultProblem()` write for the same failure,
  and the hub filter's default message, because all of them translate through the same helper. Pass
  `options.MessageSeparator` if you changed it. A problem code, a per-message field or a status override
  changes other members of the body, not `detail`; an `IResultProblemDetailsEnricher` or a
  `CustomizeProblemDetails` callback that rewrites `detail` is the one exception.
- `translator.TryTranslate(message, out var text)` returns `false` when no resource exists, with `text`
  set to what the handler shows instead: the translation key, or the translator's own fallback.
- `translator.Translate(key, parameters)` is `Translate(ValidationMessage.Create(key, parameters))`, with
  the same parameter check.

All three translate the `TranslationKey` and fall back to it when the translator returns an empty string.

```csharp
app.MapGet("/users/{id:guid}/status", async (Guid id, IUserService users, IResultMessageTranslator translator, CancellationToken ct) =>
{
    var result = await users.GetAsync(id, ct);
    return result.IsSuccessful ? "active" : translator.Describe(result);
});

public sealed class LockHints(IResultMessageTranslator translator, ILogger<LockHints> logger)
{
    public string Hint(ValidationMessage message)
    {
        if (!translator.TryTranslate(message, out var text))
            logger.LogWarning("No translation for {Key}", message.TranslationKey);

        return text;
    }

    public string Locked() => translator.Translate(ValidationKeys.Legacy.Locked);
}
```

`TryTranslate` asks the translator when it implements `ITryResultMessageTranslator`, as the shipped
translator, `KeyResultMessageTranslator` and `KeyWithParametersResultMessageTranslator` do. The last two
have no translations, so they always answer `false`; `KeyWithParametersResultMessageTranslator` sets `text`
to the key with its parameters, sensitive ones as `***`. For any other translator it treats an empty text, or a text
equal to the translation key, as missing. Implement `ITryResultMessageTranslator` on your own translator when
it knows whether a resource exists.
