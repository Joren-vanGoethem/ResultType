# JV.ResultUtilities.AspNetCore.OpenApi

OpenAPI support for [JV.ResultUtilities.AspNetCore](https://www.nuget.org/packages/JV.ResultUtilities.AspNetCore):
the error responses of a `Microsoft.AspNetCore.OpenApi` document describe the problem body the package writes,
`ResultProblemDetails`, without a `[ProducesResponseType(typeof(ResultProblemDetails), …)]` on every action.

```csharp
// Program.cs
builder.Services.AddResultProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddResultProblemDetailsOpenApi();

var app = builder.Build();
app.UseExceptionHandler();
app.MapOpenApi();
```

```csharp
[HttpGet("{id:guid}")]
[ProducesResponseType<UserResponse>(200)]
[ProducesResponseType(404)]                       // → application/problem+json, ResultProblemDetails
public async Task<IActionResult> Get(Guid id) { … }

app.MapGet("/users/{id:guid}", …).Produces(404);  // minimal APIs: the same
```

- Every 4xx and 5xx response that declares no body type is documented as `application/problem+json` with a
  `$ref` to the `ResultProblemDetails` component: `[ProducesResponseType(404)]`, `.Produces(404)`.
- A response that declares the framework's plain `ProblemDetails` gets the same schema, because
  `ResultProblemDetails` extends it with optional members. This covers `.ProducesProblem(404)` and the
  `ProblemDetails` MVC infers for `[ProducesResponseType(404)]` on an `[ApiController]`. Each media type
  the response already lists keeps its key and gets the new schema.
- A response that declares any other type keeps it, including `HttpValidationProblemDetails`
  (`.ProducesValidationProblem()`) and your own error types. 2xx and 3xx responses are left alone.
- The schema has `type`, `title`, `status`, `detail`, `instance`, `traceId`, `requestId`, `errors`,
  `validation` (`key`, `field`, `message`, `parameters`, `code`) and `code`.
- `AddResultProblemDetailsOpenApi()` applies to every document, whether `AddOpenApi()` runs before or after
  it. Calling it twice adds nothing. For one document only, add the transformer yourself:
  `builder.Services.AddOpenApi("public", o => o.AddOperationTransformer(new ResultProblemDetailsOperationTransformer()))`.
- A response that declares no body is documented as the problem body even when the endpoint really answers
  with an empty body, such as a minimal API's `TypedResults.NotFound()` without `AddProblemDetails` and
  status-code pages. Declare such a response with its own type, or leave it out of the document.
- Native AOT: the document generates in a Native AOT app. `AddResultProblemDetails` adds the source-generated
  JSON metadata the `ResultProblemDetails` schema is built from.
- The package references `Microsoft.AspNetCore.OpenApi` 11.0.0 or later. It is a separate package so that
  apps without that package, or with Swashbuckle or NSwag, do not take the dependency.
