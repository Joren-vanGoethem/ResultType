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
  "traceId": "…", "requestId": "…",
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
registers. A thrown `ResultException`, a `WithResultValidation()` failure and a `ToProblemResult()` answer
carry the same status, `type`, `title`, `detail`, `instance`, `traceId`, `requestId`, `errors` and
`validation`, and log at the same level. Inject the factory to build the body yourself:
`factory.Create(httpContext, result.ValidationMessages)`.

- `WithResultValidation()` reads the validators once per endpoint from the application services, so
  register them as singletons with `AddResultValidator<T>()` or `AddResultValidation()`.
- `ResultProblemHttpResult` resolves the factory from the request services, so `AddResultProblemDetails`
  is required.
- For OpenAPI, both describe a 400 response with the `ResultProblemDetails` schema. A key that declares
  another status (`WithHttpStatus(404)`) still answers with that status; add `.ProducesProblem(404)` when
  the document should list it.

## Registering validators: `AddResultValidator<T>()` or scanning

`AddResultValidation(params Assembly[])` scans the given assemblies, or the calling assembly when you pass none, and registers every concrete `IValidator` it finds. `AddResultValidator<TValidator>()` registers one validator you name. Both install `ValidateModelFilter` once, so you can call `AddResultValidator<T>()` for each validator.

```csharp
builder.Services.AddResultValidator<CreateUserValidator>();
builder.Services.AddResultValidator<UpdateUserValidator>();
```

The package is marked trim- and Native AOT-compatible. In a trimmed or AOT app, use `AddResultValidator<TValidator>()`: its type parameter tells the trimmer to keep the validator's constructors. `AddResultProblemDetails<TTranslator>()` keeps the translator's constructors the same way.

Do not rely on scanning under Native AOT. `AddResultValidation` finds validators with `Assembly.GetTypes()`, which the trimmer cannot follow, so it is marked `[RequiresUnreferencedCode]` and the compiler warns (IL2026) at the call site. In a Native AOT binary the scan registers **no validators** and throws no exception, with or without an explicit assembly, unless something else in the app references the validator type. With no assemblies it falls back to `Assembly.GetCallingAssembly()`, which throws `NotSupportedException` when the app publishes with `StackTraceSupport=false`. Register every validator with `AddResultValidator<TValidator>()` instead.

`ValidateModelFilter` is an MVC action filter, and ASP.NET Core MVC does not support Native AOT, so the filter only runs in apps that use MVC on the JIT. `ResultExceptionHandler` itself is an `IExceptionHandler` and does not depend on MVC. Neither do `WithResultValidation()` and `ToProblemResult()`; they build with no trim or AOT analyzer warnings, which makes them the validation path for a minimal API app that publishes with Native AOT.
