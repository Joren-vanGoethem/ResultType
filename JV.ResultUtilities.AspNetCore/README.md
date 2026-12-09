# JV.ResultUtilities.AspNetCore

The ASP.NET Core bridge for [JV.ResultUtilities](https://www.nuget.org/packages/JV.ResultUtilities): one
exception handler that turns a thrown `ResultException` into an RFC 9457 problem body, with the HTTP
status coming from the failing key, structured `errors` / `validation` extensions for clients, and
request validation through `AbstractValidator<T>`.

```csharp
// Program.cs
builder.Services.AddControllers();
builder.Services.AddResultProblemDetails<ResxResultMessageTranslator>(options =>
{
    options.MapStatus(ValidationKeys.Legacy.Locked, 423);   // for keys you do not own
});
builder.Services.AddResultValidation(typeof(Program).Assembly);

var app = builder.Build();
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
- The handler answers **only** `ResultException`. Anything else returns `false` and the framework's
  default handling logs it and writes a 500 with no exception message — so this package never leaks
  one.
- A `ResultException` is always handled, whatever the client accepts, so it never reaches an
  `ExceptionHandlingPath` such as `UseExceptionHandler("/Error")`. A client whose `Accept` header
  excludes JSON (a browser sends `Accept: text/html`) gets the key's status and an empty body with no
  `Content-Type`: no JSON it did not ask for, no 500, and no Error log from the exception middleware. To
  give such clients a body, register an `IProblemDetailsWriter` whose `CanWrite` accepts their media
  type: `services.AddSingleton<IProblemDetailsWriter, HtmlProblemDetailsWriter>()`.
- Status per message: `WithHttpStatusCode` (or the int `WithHttpStatus`) on the key, else `options.MapStatus`, else `DefaultStatusCode`
  (400). Several messages: all equal → that status; otherwise any 5xx → the highest, else the default.
- Validation failures are logged at `Information` (configurable). They are client errors.

`IResultMessageTranslator` is the one seam you implement: `string Translate(ValidationMessage)`. The
fallback returns the key. `message.Parameters` is formatted with the invariant culture (`1.5`, never `1,5`). To show numbers or dates in the reader's language, format the raw values in `message.NamedParameters` with `CultureInfo.CurrentCulture`. `ValidateModelFilter` runs every registered `IValidator` against matching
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
builder.Services.AddResultProblemDetails<ResxResultMessageTranslator>();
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

- **Enums and other parameter types.** An enum value, a custom type, or a lenient message's surplus value cannot be listed in the package's context. Add the type to the app's own context, `[JsonSerializable(typeof(OrderState))]`, and the enum is written as its number. Without that, writing the body throws `NotSupportedException` and the request answers 500.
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
  its `traceparent`.
