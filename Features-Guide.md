# Features Guide

A practical guide to every feature in JV.ResultUtilities, with real-world examples and guidance on when to use what.

## Table of Contents

- [Result Creation](#result-creation)
- [Accessing Values Safely](#accessing-values-safely)
  - [Switching with AsUnion](#switching-with-asunion)
- [Functional Combinators](#functional-combinators)
  - [Map](#map)
  - [Bind](#bind)
  - [Match](#match)
  - [Ensure](#ensure)
  - [Do / DoAsync](#do--doasync)
- [Merging Results](#merging-results)
- [Collection Operations](#collection-operations)
  - [TraverseAll](#traverseall)
  - [TraversePartialWithErrors](#traversepartialwitherrors)
  - [Choosing the Right Traverse](#choosing-the-right-traverse)
- [Casting Failed Results](#casting-failed-results)
- [Implicit Conversions](#implicit-conversions)
- [Validation Messages](#validation-messages)
  - [Defining Validation Keys](#defining-validation-keys)
  - [Parameter Passing](#parameter-passing)
  - [Trimming and Native AOT](#trimming-and-native-aot)
  - [Field Names](#field-names)
  - [Key Metadata](#key-metadata)
  - [Named Parameters](#named-parameters)
  - [Culture](#culture)
  - [Matching on Keys](#matching-on-keys)
  - [Lenient Creation](#lenient-creation)
  - [Raw Parameters](#raw-parameters)
  - [Sensitive Parameters](#sensitive-parameters)
  - [Problem Codes and Response Headers](#problem-codes-and-response-headers)
  - [Enum-like Parameters](#enum-like-parameters)
- [Validation Pipeline](#validation-pipeline)
  - [Sync Rules](#sync-rules)
  - [Async Rules](#async-rules)
  - [Short-Circuit Mode](#short-circuit-mode)
- [Exception Bridging](#exception-bridging)
  - [Logging a Failure's Keys](#logging-a-failures-keys)
  - [Ending a Method with a Failure](#ending-a-method-with-a-failure)
  - [Extensions on a Thrown Failure](#extensions-on-a-thrown-failure)
- [ASP.NET Core (JV.ResultUtilities.AspNetCore)](#aspnet-core-jvresultutilitiesaspnetcore)
  - [Choosing one status for several messages](#choosing-one-status-for-several-messages)
  - [Runtime fields in `errors` and `validation`](#runtime-fields-in-errors-and-validation)
  - [Problem codes, headers, extensions and enrichers](#problem-codes-headers-extensions-and-enrichers)
  - [Unexpected exceptions and failure observers](#unexpected-exceptions-and-failure-observers)
  - [OpenAPI problem responses and problem types](#openapi-problem-responses-and-problem-types)
- [Async Pipelines](#async-pipelines)
  - [Passing a cancellation token](#passing-a-cancellation-token)
  - [Performance](#performance)
- [Testing (JV.ResultUtilities.Testing)](#testing-jvresultutilitiestesting)
  - [Result Assertions](#result-assertions)
  - [Finding Every Key](#finding-every-key)
  - [Translation Coverage](#translation-coverage)

---

## Result Creation

`Result` (no value) and `Result<T>` (with value) are the two result types. Create them with static factory methods.

```c#
// Success — no value
Result ok = Result.Ok();

// Success — with value
Result<User> user = Result.Ok(new User("Alice", "alice@example.com"));

// Failure — from a validation key
var NotFoundKey = ValidationKeyDefinition.Create("user.not.found")
    .WithStringParameter("userId");

Result error = Result.Error(NotFoundKey, "user-123");

// Failure — typed, for when your return type is Result<T>
Result<User> typedError = Result.Error<User>(NotFoundKey, "user-123");
Result<User> trimSafe = Result<User>.Error(NotFoundKey, "user-123"); // same failure; no trim warning in an AOT app

// Failure — from an existing validation message
var message = ValidationMessage.Create(NotFoundKey, "user-123");
Result<User> fromMessage = Result.Error(message);

// Failure — from multiple messages
Result<User> multiError = Result.Error(new[] { message1, message2 });
```

**When to use what:**
- `Result.Ok()` / `Result.Ok(value)` for successful outcomes
- `Result.Error(key, params)` for non-generic results (e.g., `Result ValidateSomething()`)
- `Result.Error<T>(key, params)` for typed results (e.g., `Result<User> GetUser()`)
- `Result.Error(validationMessages)` when you've accumulated a list of errors

---

## Accessing Values Safely

`Result<T>.Value` throws `InvalidOperationException` if the result is a failure. Always check first or use combinators.

```c#
Result<Order> orderResult = GetOrder(orderId);

// Option 1: Check first
if (orderResult.IsSuccessful)
{
    var order = orderResult.Value;
    ProcessOrder(order);
}

// Option 2: Use Match (preferred — forces you to handle both cases)
var response = orderResult.Match(
    onSuccess: order => (IActionResult)Ok(MapToDto(order)),
    onFailure: errors => BadRequest(errors)
);

// Option 3: Use Map/Bind to chain operations (value is never accessed directly)
var dto = orderResult
    .Map(order => MapToDto(order))
    .Match(
        onSuccess: dto => (IActionResult)Ok(dto),
        onFailure: errors => NotFound(errors)
    );
```

**When to use what:**
- `Match` when you need to produce a final value (e.g., an HTTP response) from either case
- `Map`/`Bind` chains when you're transforming data through multiple steps
- `IsSuccessful` + `.Value` only in performance-critical code where you control both sides

### Switching with AsUnion

`result.AsUnion()` views a `Result<T>` as a C# 15 union of `T` or `ResultFailure`. Switch over it with a `switch` expression, and the compiler checks that you handled both outcomes: you need no discard arm, and leaving one out is warning `CS8509` (an error under `TreatWarningsAsErrors`). Unlike `Match`, the arms are not delegates: they can `await`, take `when` guards and use the method's locals without a closure. `AsUnion` is in `JV.ResultUtilities.Extensions`, next to `Match`.

```c#
Result<Order> orderResult = GetOrder(orderId);

IActionResult response = orderResult.AsUnion() switch
{
    Order order => Ok(MapToDto(order)),
    ResultFailure f when f.HasError(OrderKeys.NotFound) => NotFound(f.Keys),
    ResultFailure f => BadRequest(f.Keys),
};
```

`ResultFailure` holds the result's messages: `Messages`, `Keys` (the translation keys, in order), and `HasError(key)`, which matches keys the way `result.HasError(key)` does.

The view is a struct that copies nothing, and the compiler matches it through non-boxing `TryGetValue` members, so a switch over a `Result<int>` allocates 0 bytes. `Result<T>` itself is unchanged: `Value`, `Match`, `is Result<int>` patterns and its JSON shape all work as before. Serialize the result, not the view.

The cases are types, not tags. Three things follow:

- **A successful `null` value matches the `null` arm**, not the `T` arm. For a `Result<string?>` the compiler asks for that arm (`CS8655`):
  ```c#
  string text = nameResult.AsUnion() switch
  {
      string name => name,
      ResultFailure f => f.Keys[0],
      null => "(no name)",   // a successful result holding null
  };
  ```
- **A generic `T` needs a `null` arm too**, because `T` may be a nullable type:
  ```c#
  static string Describe<T>(Result<T> result) => result.AsUnion() switch
  {
      T value => $"ok: {value}",
      ResultFailure f => $"failed: {string.Join(", ", f.Keys)}",
      null => "ok: null",
  };
  ```
- **When a `ResultFailure` is also a `T`** (`Result<ResultFailure>`, `Result<object>`), the `ResultFailure` arm matches a failure and a successful value of type `ResultFailure` alike, so the view cannot tell them apart. Check `IsSuccessful` or use `Match` for those.

`default(ResultUnion<T>)` matches only `null`; always get the view from `AsUnion()`. The non-generic `Result` has no view: it has no value to read on the wrong branch, so `if (result.IsFailure)` or `Match` already covers it.

**Use AsUnion when:** you want an exhaustive `switch` with `when` guards, or arms that `await`. `Result<T>` itself may become the union in a later major version, so `result switch { … }` works without `AsUnion()`; that change alters existing patterns and the JSON shape, so it waits for the language feature to settle.

---

## Functional Combinators

### Map

Transforms the value inside a successful result. If the result is a failure, the transformation is skipped and errors are forwarded.

```c#
// Scenario: convert a domain entity to a DTO
Result<UserDto> dto = GetUser(userId)
    .Map(user => new UserDto(user.Name, user.Email));

// Async variant — when the transformation itself is async
Result<byte[]> avatar = await GetUser(userId)
    .MapAsync(async user => await blobStore.DownloadAsync(user.AvatarPath));

// MapSync — when you have a Task<Result<T>> but a synchronous mapper
Result<string> name = await GetUserAsync(userId)
    .MapSync(user => user.Name);
```

**Use Map when:** the transformation always succeeds (it cannot fail on its own).

### Bind

Chains an operation that itself returns a `Result<T>`. Unlike Map, the chained operation can fail.

```c#
// Scenario: look up a user, then load their subscription (which might not exist)
Result<Subscription> sub = GetUser(userId)
    .Bind(user => GetSubscription(user.SubscriptionId));

// Async variant
Result<Invoice> invoice = await GetUserAsync(userId)
    .BindAsync(async user => await billingService.GetLatestInvoiceAsync(user.Id));

// BindSync — Task<Result<T>> + synchronous binder
Result<Address> address = await GetUserAsync(userId)
    .BindSync(user => ValidateAddress(user.Address));
```

**Use Bind when:** the next step can also fail (returns a `Result`).

### Match

Pattern-matches on success/failure to produce a final value. This is typically your "exit ramp" from the Result world.

```c#
// Scenario: ASP.NET controller returning an IActionResult
[HttpGet("{id}")]
public async Task<IActionResult> GetOrder(int id)
{
    return await orderService.FindAsync(id)
        .MatchAsync(
            onSuccess: order => (IActionResult)Ok(order),
            onFailure: errors => NotFound(new { errors = errors.Select(e => e.TranslationKey) })
        );
}
```

**Use Match when:** you need to leave the Result monad and produce a concrete value for both cases.

### Ensure

Validates a condition on the value. If the predicate returns false, the result becomes a failure.

```c#
var AgeMinimumKey = ValidationKeyDefinition.Create("user.age.minimum")
    .WithIntParameter("age")
    .WithIntParameter("minimum");

Result<User> validatedUser = GetUser(userId)
    .Ensure(user => user.Age >= 18, AgeMinimumKey, user.Age, 18);
```

**Use Ensure when:** you need to add a validation check in the middle of a chain.

### Do / DoAsync

Execute a side-effect on a successful result without changing the value. The result passes through unchanged.

```c#
// Scenario: log an audit event after a successful operation
Result<Order> order = CreateOrder(request)
    .Do(o => logger.LogInformation("Order {OrderId} created", o.Id));

// Async side-effect on a Task<Result<T>>
Result<Order> order = await CreateOrderAsync(request)
    .DoAsync(async o => await eventBus.PublishAsync(new OrderCreatedEvent(o.Id)));
```

**Use Do/DoAsync when:** you need logging, event publishing, metrics, or other side-effects that shouldn't change the result.

---

## Merging Results

`ValidationMessages` on every result is an `IReadOnlyList<ValidationMessage>`: whatever sequence a
factory or `Merge` receives is copied once, so checking `IsSuccessful` repeatedly, indexing, or calling
`HasError` never re-enumerates a lazy source, and a caller-owned `List<T>` mutated afterwards does not
change a result that already exists.

Combine multiple independent results into one.

```c#
// Scenario: validate several fields independently, then combine
Result nameResult = ValidateName(request.Name);
Result emailResult = ValidateEmail(request.Email);
Result ageResult = ValidateAge(request.Age);

// Merge non-generic results
Result combined = new[] { nameResult, emailResult, ageResult }.MergeResults();

if (combined.IsFailure)
    return BadRequest(combined.ValidationMessages); // all errors at once

// Merge typed results
Result<Name> name = ParseName(input);
Result<Email> email = ParseEmail(input);

Result<IEnumerable<object>> merged = new[] { name.Map(n => (object)n), email.Map(e => (object)e) }
    .MergeResults();

// Merge a typed result with non-generic results
Result<User> user = GetUser(userId)
    .MergeResults(new[] { ValidatePermissions(userId), ValidateQuota(userId) });
```

**Use MergeResults when:** you have independent validations or operations that should all run and you want a combined error report.

The collection overloads of `MergeResults` keep the input order: messages appear in the order of the
results, and a merged typed result lists the successful values in that order, as a read-only list. A merged
typed result fails when any input failed, and then carries only the failures' messages. Merging reads the
source once and builds a single result, so the cost grows linearly with the number of results and messages.

The async overloads await the tasks one at a time, in order. If a task faults or is cancelled, the merge
stops there and rethrows; later tasks are not awaited.

---

## Collection Operations

### TraverseAll

Transforms every item in a collection. If **any** item fails, the entire result is a failure containing all errors.

```c#
// Scenario: validate and import a batch of records — all must succeed
var importResults = await records.TraverseAllAsync(async record =>
{
    var validated = ValidateRecord(record);
    if (validated.IsFailure) return validated.Cast<ImportedRecord>();

    return await importService.ImportAsync(record);
});

if (importResults.IsFailure)
{
    // None were imported — show all validation errors
    return BadRequest(importResults.ValidationMessages);
}

var imported = importResults.Value; // all records

// Parallel variant — for I/O-bound transforms where order doesn't matter
var results = await urls.TraverseAllParallelAsync(async url =>
    await httpClient.FetchAsync(url));
```

**Use TraverseAll when:** it's all-or-nothing — either every item succeeds or the whole batch fails.

### TraversePartialWithErrors

Transforms a collection, keeping successful results and collecting errors separately. The operation always "succeeds" — you get the good results plus a list of what went wrong.

```c#
// Scenario: send notifications to a list of users — some might fail, but don't block the rest
var (sent, errors) = users.TraversePartialWithErrors(user =>
{
    if (string.IsNullOrEmpty(user.Email))
        return Result.Error<NotificationResult>(EmailMissingKey, user.Id);

    return Result.Ok(new NotificationResult(user.Id, "queued"));
});

logger.LogInformation("Sent {Count} notifications", sent.Value.Count());
if (errors.Any())
    logger.LogWarning("Failed for {Count} users: {Errors}", errors.Count(), errors);

// Async sequential variant
var (results, errors) = await items.TraversePartialWithErrorsAsync(async item =>
    await ProcessItemAsync(item));

// Async parallel variant — for independent I/O-bound operations
var (results, errors) = await items.TraversePartialWithErrorsParallelAsync(async item =>
    await externalService.CallAsync(item));
```

**Use TraversePartialWithErrors when:** you want to process as many items as possible and report failures separately (e.g., batch notifications, data migration).

### Choosing the Right Traverse

| Scenario | Method | Behavior |
|----------|--------|----------|
| All must succeed (e.g., transaction) | `TraverseAll` | Fails if any item fails |
| All must succeed, async sequential | `TraverseAllAsync` | Same, awaits one by one |
| All must succeed, async parallel | `TraverseAllParallelAsync` | Same, runs all concurrently |
| Best-effort (process what you can) | `TraversePartialWithErrors` | Returns successes + error list |
| Best-effort, async sequential | `TraversePartialWithErrorsAsync` | Same, awaits one by one |
| Best-effort, async parallel | `TraversePartialWithErrorsParallelAsync` | Same, runs all concurrently |

**Sequential vs Parallel:** Use sequential when operations depend on shared state or you need to respect rate limits. Use parallel for independent I/O-bound operations (API calls, database reads).

---

## Casting Failed Results

`Cast<TResult>()` converts a failed result to a different type, forwarding all validation messages. Only works on failures.

```c#
// Scenario: a shared validation method returns Result<string>, but you need Result<User>
Result<string> validationResult = ValidateInput(request);

if (validationResult.IsFailure)
    return validationResult.Cast<User>(); // forward errors as Result<User>

// Continue with the validated input
return CreateUser(validationResult.Value);
```

**Use Cast when:** you need to re-type a failed result in a method that returns a different `Result<T>`. For successful results, use `Map` instead.

---

### Result.Fail&lt;T&gt;

The implicit `Result` → `Result<T>` conversion only works for failures and throws `NotSupportedException`
at runtime when the source succeeded. `Result.Fail<T>(failure)` is the explicit spelling: the intent is
visible at the call site and it throws a clear `InvalidOperationException` on misuse.

```c#
var check = ValidateName(name);
if (check.IsFailure)
    return Result.Fail<User>(check);   // instead of the implicit `return check;`
```

## Implicit Conversions

The library provides implicit operators for concise code:

```c#
// Return a value directly from a Result<T>-returning method
public Result<User> GetDefaultUser()
{
    return new User("Guest", "guest@example.com"); // implicitly wraps in Result.Ok
}

// Return a validation message as a failure
public Result<User> GetUser(string id)
{
    if (string.IsNullOrEmpty(id))
        return ValidationMessage.Create(IdRequiredKey); // implicitly wraps in Result.Error

    return userRepository.Find(id);
}

// Convert a non-generic failure to Result<T> (only works for failures)
public Result<User> CreateUser(UserRequest request)
{
    Result validation = ValidateRequest(request);
    if (validation.IsFailure)
        return validation; // implicit conversion — carries errors over

    return Result.Ok(new User(request.Name, request.Email));
}
```

**Gotcha:** Converting a successful `Result` (non-generic) to `Result<T>` throws `NotSupportedException` — there's no value to carry over. This only works for failures.

---

## Validation Messages

### Defining Validation Keys

`ValidationKeyDefinition` defines type-safe validation message templates with strongly-typed parameters.

```c#
// Simple key — no parameters
private static readonly ValidationKeyDefinition NameRequiredKey =
    ValidationKeyDefinition.Create("user.name.required");

// With typed parameters
private static readonly ValidationKeyDefinition AgeTooLowKey =
    ValidationKeyDefinition.Create("user.age.too.low")
    .WithIntParameter("age")
    .WithIntParameter("minimum", 18); // 18 is the default value

// Separate key and translation key (for i18n systems)
private static readonly ValidationKeyDefinition EmailInvalidKey =
    ValidationKeyDefinition.Create("user.email.invalid", "The email address '{email}' is not valid.")
    .WithEmailParameter("email");

// Supported parameter types:
// .WithStringParameter("name")
// .WithIntParameter("count")
// .WithDecimalParameter("amount")
// .WithBooleanParameter("isActive")
// .WithDateTimeParameter("createdAt")
// .WithEmailParameter("email")     — validates email format
// .WithUriParameter("website")     — validates URI format
// .WithGuidParameter("id")
```

### Parameter Passing

Multiple ways to supply parameters when creating messages or errors:

```c#
var OrderErrorKey = ValidationKeyDefinition.Create("order.error")
    .WithStringParameter("orderId")
    .WithDecimalParameter("amount")
    .WithStringParameter("reason", "Unknown"); // default value

// 1. Positional array — matched by order
Result.Error(OrderErrorKey, new object[] { "ORD-123", 99.99m, "Insufficient funds" });

// 2. Anonymous object — matched by name (order doesn't matter)
Result.Error(OrderErrorKey, new { reason = "Insufficient funds", orderId = "ORD-123", amount = 99.99m });

// 3. Dictionary — for dynamic parameters
var parameters = new Dictionary<string, object>
{
    ["orderId"] = "ORD-123",
    ["amount"] = 99.99m
    // "reason" uses its default value "Unknown"
};
Result.Error(OrderErrorKey, parameters);

// 4. Single value — when only one parameter has no default
Result.Error(EmailInvalidKey, "not-an-email"); // maps to "email" parameter

// 5. No parameters — when all have defaults
var AllDefaultsKey = ValidationKeyDefinition.Create("all.defaults")
    .WithStringParameter("env", "production")
    .WithIntParameter("retries", 3);
ValidationMessage.Create(AllDefaultsKey); // uses all defaults
```

For anonymous objects and other plain objects, the library looks up the type's readable properties once and caches that list per type. Reading the values still uses reflection (`PropertyInfo.GetValue`) on every message, so the cache removes the property lookup, not all reflection cost.

Any other enumerable, such as a `List<T>` or an `int[]`, fills the parameters by position when it has one item per parameter. Otherwise it is one value when the single target parameter accepts it as a whole, and a property bag read by name when it does not. So `new List<int> { 1, 2, 3 }` for a key with one int parameter `Count` resolves to the list's `Count` property, `3`. `ValidateParameters`, `ResolveParameterValues`, `FormatParameters` and `Create` share this decision, so a value `ValidateParameters` accepts never makes `Create` throw. See [Other Enumerables](Validation-System.md#6-other-enumerables).

### Trimming and Native AOT

Every package sets `IsAotCompatible`, so each builds with the trim and AOT analyzers and reports no warnings. In `JV.ResultUtilities.Testing`, only a call to `ValidationKeyCatalog.FromAssemblyClosure` warns, because that method is marked `[RequiresUnreferencedCode]`; see [Testing](#testing-jvresultutilitiestesting). In your own trimmed or Native AOT app, what matters is which overload a call binds to.

These calls are safe and raise no warning:

```c#
ValidationMessage.Create(key, new { max = 5 });                  // generic Create<TArgs>: keeps the anonymous type's properties
ValidationMessage.Create(key, new object[] { 5, "Name" });       // positional
ValidationMessage.Create(key, 5, "Name");                        // params
ValidationMessage.Create(key, new Dictionary<string, object> { ["max"] = 5 });
ValidationMessage.Create(key, 42);                               // single value
ValidationMessage.Create(key, null);                             // binds the object?[] overload: defaults
Result.Error(key, new { max = 5 });                              // generic Error<TArgs>; converts implicitly to Result<T>
Result<User>.Error(NotFound, id);                                // typed failure, single value: generic Error<TArgs>
Result<User>.Error(NotFound, new { id });                        // typed failure, anonymous object
Result.Error<User>(key, new object[] { id });                    // typed failure, positional
RuleFor(x => x.Name).Must(Valid).WithMessage(key, x => new { max = 5 }); // generic WithMessage<TArgs>
```

For a typed failure in an AOT app, write `Result<User>.Error(key, value)`. `Result.Error<User>(key, value)` takes the value as `object`, because C# cannot infer a second type argument once you write `<User>` yourself, so it warns even for a single `Guid` or `string`.

The generic overloads take the parameters as `TArgs`, annotated with `[DynamicallyAccessedMembers(PublicProperties)]`, so the trimmer keeps the public properties of the type the compiler sees. An anonymous object's static type is its runtime type, so nothing is lost. When the static type is not the runtime type, the generic overloads read the static type's properties, and three call shapes behave differently from 11.0:

1. **A variable typed as a base class or interface holding a derived instance.** `BaseArgs args = new DerivedArgs { ... }; ValidationMessage.Create(key, args);` reads only the properties `BaseArgs` declares. Cast it to `object` (`ValidationMessage.Create(key, (object)args)`) to read the runtime type, which warns in a trimmed app.
2. **A generic pass-through whose type argument is `object`.** In a helper such as `ValidationMessage Wrap<T>(ValidationKeyDefinition key, T x) => ValidationMessage.Create(key, x);`, called with an `object` variable, `T` is `object`, which has no properties. A cast at the call site does not help, because `T` is still `object` inside the helper. Call the object-typed overload explicitly inside a non-generic helper, `ValidationMessage.Create(key, (object?)x)`, or annotate the helper's own type parameter with `[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)]` and call it with the concrete type.
3. **A variable typed as an interface that inherits another interface.** `Type.GetProperties()` on an interface does not return the members of the interfaces it inherits, so for `ILimitArgs : IMaxArgs` only `ILimitArgs`'s own properties are read. Pass the concrete type, or cast to `object`.

In all three cases the `ArgumentException` names the static type it read and the runtime type it got, and points to the object-typed overload.

These calls still read the runtime type with reflection, so they carry `[RequiresUnreferencedCode]` and the compiler warns (IL2026) in a trimmed or AOT app:

- any overload whose parameters argument is typed `object`: `ValidationMessage.Create(key, (object)x)`, `Result.Error(key, (object)x)`, the protected `ValidationMessage(key, object)` constructor, and `ValidationKeyDefinition.ValidateParameters` / `FormatParameters` / `ResolveParameterValues(object)`. A `null` literal passed to one of the three `ValidationKeyDefinition` methods binds the `object` overload and warns; pass `(object?[]?)null` to stay on the safe path;
- `Result.Error<T>(key, object? parameter)`. Use `Result<T>.Error(key, value)` instead, or pass an `object[]`;
- `WithMessage(key, Func<T, object>)`, when the factory is typed to return `object`. A lambda that returns the anonymous object without casting it to `object` binds to the generic overload.

A subclass of `ValidationMessage` that passes positional values or `null` binds to the protected `ValidationMessage(key, object?[]?)` constructor, which raises no warning.

`AbstractValidator.RuleFor` compiles its expression with `Expression.Compile()`. That raises no warning: under Native AOT the runtime interprets the expression instead of generating code, so the accessor works but runs slower than on the JIT.

For ASP.NET Core registration, see the `JV.ResultUtilities.AspNetCore` README: register validators with `AddResultValidator<TValidator>()`. Under Native AOT the assembly-scanning `AddResultValidation()` registers no validators.

### Field Names

Associate a validation key with a form field for easier error mapping in UIs:

```c#
private static readonly ValidationKeyDefinition EmailRequiredKey =
    ValidationKeyDefinition.Create("user.email.required")
    .WithFieldName("email");

// In your frontend, you can use FieldName to display errors next to the right input
var message = ValidationMessage.Create(EmailRequiredKey);
var fieldName = message.KeyDefinition.FieldName; // "email"
```

**Use FieldName when:** your API returns validation errors that a frontend needs to map to specific form fields.

`FieldName` is fixed per key. When the field is known only at runtime, such as `tags[2]` or
`references[0].url`, attach it to the message instead. A key can name the parameter that holds the field:

```c#
private static readonly ValidationKeyDefinition TagInvalid =
    ValidationKeyDefinition.Create("tag.invalid")
    .WithStringParameter("path")
    .WithStringParameter("value")
    .WithFieldParameter("path");     // after the builder that declares "path"

var message = ValidationMessage.Create(TagInvalid, "tags[2]", "x y");
var field = message.Field;           // "tags[2]"
```

Or attach the field where you create the failure, to one message or to every message of a result:

```c#
var single = ValidationMessage.Create(EmailRequiredKey).AtField("contacts[3].email");
var failure = Result.Error(EmailRequiredKey).AtField("contacts[3].email");
var typed = Result<User>.Error(EmailRequiredKey).AtField("contacts[3].email");
```

`message.Field` resolves the field. The first of these that is set wins:

1. the field `AtField` attached to the message;
2. the value of the key's field parameter, unless it is empty or whitespace;
3. the key's `FieldName`;
4. none: `Field` is `null`.

- `AtField` returns a copy. The message keeps its runtime type, key and parameters; calling `AtField`
  again replaces the field. `Result.AtField` and `Result<T>.AtField` set the field on **every** message of
  a failure, replacing the field each message had. On a successful result they return the result unchanged.
- `WithFieldParameter` throws `ArgumentException` when the key declares no parameter with that name, as
  `WithSensitiveParameter` does. It stores the name in `Metadata` under `ValidationKeyMetadata.FieldParameter`,
  so later `With…` calls keep it; `key.FieldParameter` reads it back.
- The field is kept as given. `FieldPath` converts between names and RFC 6901 JSON pointers:
  `FieldPath.ToJsonPointer("references[0].url")` is `/references/0/url`, and `FieldPath.ToName` converts back.
  A field that already starts with `/` is already a pointer, and `ToJsonPointer` returns it unchanged.
  Inside a segment, `~` becomes `~0` and `/` becomes `~1`.
- If the field parameter is also sensitive ([Sensitive Parameters](#sensitive-parameters)),
  `message.RedactedField` is `***`, and the problem body and a serialized result show that. `Field` keeps the
  real value in code. A field from `AtField` or `FieldName` is never redacted.

### Key Metadata

Attach arbitrary, immutable metadata to a key so a consuming layer can read semantics the core library
does not interpret. The one entry the library *does* define a typed helper for is the HTTP status an API
should answer with — `System.Net.HttpStatusCode` is a base-library type, so the domain can declare it
without a web dependency:

```c#
private static readonly ValidationKeyDefinition NotFoundKey =
    ValidationKeyDefinition.Create("user.not.found")
    .WithGuidParameter("id")
    .WithHttpStatusCode(HttpStatusCode.NotFound);

// At the API boundary — on the key, a message, or the whole result:
if (message.KeyDefinition.TryGetHttpStatusCode(out var status)) ...
if (result.TryGetHttpStatusCode(out var status))      // one status for all its messages
    response.StatusCode = (int)status;                 // see the rule below
// else fall back to 400
```

When a failure carries several statuses, `WithHttpStatusPriority(int)` says which key decides:

```c#
private static readonly ValidationKeyDefinition ShippedKey =
    ValidationKeyDefinition.Create("order.shipped")
    .WithHttpStatusCode(HttpStatusCode.Conflict);

private static readonly ValidationKeyDefinition OrderNotFoundKey =
    ValidationKeyDefinition.Create("order.not.found")
    .WithHttpStatusCode(HttpStatusCode.NotFound)
    .WithHttpStatusPriority(1);                        // "not found" outranks every other refusal

Result.Create([ValidationMessage.Create(ShippedKey), ValidationMessage.Create(OrderNotFoundKey)])
    .GetHttpStatusCode();                              // NotFound; without the priority, Conflict
```

`result.TryGetHttpStatusCode` applies one rule, `HttpStatusSelection.SelectStatus`:

1. Only messages whose key declares a status take part. With none, it returns `false`.
2. The key with the highest priority wins. A key without `WithHttpStatusPriority` has priority 0, so a
   negative priority yields to every other key.
3. On a tie, the highest status wins: 409 outranks 404, and a 5xx outranks a 4xx.

The ASP.NET Core exception handler applies the same rule, so for the same failure it answers
`result.GetHttpStatusCode()`, or its default status when that is `null`. See
[ASP.NET Core](#aspnet-core-jvresultutilitiesaspnetcore) for the handler options that refine it.

Anything else goes through the general bag:

```c#
var key = ValidationKeyDefinition.Create("user.email.taken")
    .WithMetadata("severity", "warning");

key.TryGetMetadata<string>("severity", out var severity);  // "warning"
```

`WithMetadata` / `WithHttpStatusCode` return a copy (like `WithFieldName`) and replace an existing entry
with the same name. Every `With…Parameter` builder keeps the `FieldName` and `Metadata` of the key it
extends, so you can annotate a key at any point in the chain. These two keys are equal:

```c#
var statusFirst = ValidationKeyDefinition.Create("user.not.found")
    .WithHttpStatusCode(HttpStatusCode.NotFound)
    .WithFieldName("id")
    .WithGuidParameter("id");

var statusLast = ValidationKeyDefinition.Create("user.not.found")
    .WithGuidParameter("id")
    .WithFieldName("id")
    .WithHttpStatusCode(HttpStatusCode.NotFound);
```

`ValidationKeyMetadata.HttpStatusCode` is the entry name the typed helpers use, so a value stored by hand
under it (an `int` or an `HttpStatusCode`) is read back the same way.

A key can declare more of its response than the status: a machine-readable problem code, response headers
and `Retry-After`. See [Problem Codes and Response Headers](#problem-codes-and-response-headers).

**Use Metadata when:** the meaning of a key (status code, severity, category) should live next to the key
instead of in a second registry that has to be kept in sync.

### Named Parameters

`ValidationMessage.Parameters` is the formatted `string[]` in declaration order. `NamedParameters` exposes
the same values, raw and keyed by the parameter names declared on the key, with defaults applied:

```c#
var key = ValidationKeyDefinition.Create("job.interval.out.of.range")
    .WithIntParameter("value")
    .WithIntParameter("minimum")
    .WithIntParameter("maximum", 3600);

var message = ValidationMessage.Create(key, new { minimum = 10, value = 7 });

message.Parameters;                  // ["7", "10", "3600"]
message.NamedParameters["value"];    // 7   (int, not "7")
message.NamedParameters["maximum"];  // 3600 (the default)
```

`ValidationKeyDefinition.ResolveParameterValues(object?)` is the public building block: it returns one
raw value per declared parameter for any accepted input shape, and `FormatParameters` is defined as
"resolve, then format", so the two can never disagree about which value fills which slot.

For a lenient message (`CreateLenient`) names are matched by position and any surplus value is keyed by
its index (`"2"`).

**Use NamedParameters when:** serialising errors for a client — `parameters.maximum` beats guessing which
`{n}` placeholder a value was.

### Culture

`Parameters` formats numbers, dates, times, enums and GUIDs (every `IFormattable` value) with the
invariant culture, so the text does not depend on the culture of the thread that creates the message:

```c#
var amountKey = ValidationKeyDefinition.Create("payment.amount.exceeded")
    .WithDecimalParameter("amount")
    .WithDecimalParameter("limit");

CultureInfo.CurrentCulture = new CultureInfo("nl-BE");
var message = ValidationMessage.Create(amountKey, new object[] { 1.5m, 100m });

// message.Parameters                -> ["1.5", "100"], never "1,5"
// message.NamedParameters["amount"] -> 1.5m, the raw decimal
```

Values that are not `IFormattable`, such as records, tuples and anonymous objects, use their own
`ToString()`, which may still follow the current culture. A string value is kept exactly as you passed it.

String input to a numeric, date, time or time-span parameter must be in the invariant format. ISO 8601
dates and times (`"2026-12-08"`, `"2026-12-08T14:30:00"`) and `"1.5"` are accepted on every server.
Strings in a culture's own format fail validation, and `Create` throws `ArgumentException` for them:
a day-first date such as `"25/12/2026"`, a comma-decimal number with grouping such as `"1.234,5"`, or a
comma-fraction time span such as `"01:30:00,5"`. Invariant number parsing allows thousands separators, so
`"1,5"` passes a decimal parameter (as 15) and is kept as `"1,5"`.

If your translator shows numbers or dates in the reader's language, format the raw values in
`NamedParameters` with `CultureInfo.CurrentCulture` instead of using `Parameters`. Request localization
sets `CurrentCulture` per request; `CurrentUICulture` only picks the resource strings.

```c#
var args = message.KeyDefinition.Parameters
    .Select(p => message.NamedParameters.GetValueOrDefault(p.Name))
    .ToArray();
var text = string.Format(CultureInfo.CurrentCulture, template, args);
```

Before 11.1.0, `Parameters` used the creating thread's `CurrentCulture`, and string input was parsed with it.

The ASP.NET Core package's `StringLocalizerResultMessageTranslator<TResource>` does this for you when you
set `FormatParametersInCurrentCulture`; by default it fills the placeholders with the invariant `Parameters`.

### Matching on Keys

`HasError`, `HasErrorWithPrefix` and `MessagesFor` are defined on `ResultType`, so they work on both
`Result` and `Result<T>`:

```c#
var result = await service.DeleteAsync(id);

if (result.HasError(ValidationKeys.User.NotFound))   // by definition (compares the Key string)
    return NotFound();
if (result.HasError("User.Locked"))                  // by key string
    return Conflict();
if (result.HasErrorWithPrefix("User."))              // any key of that entity
    ...

foreach (var m in result.MessagesFor(ValidationKeys.User.NotFound))
    logger.LogInformation("missing user {Id}", m.NamedParameters["id"]);

result.ThrowIfFailure();
```

Two `ValidationKeyDefinition` instances created for the same key string match each other, so a
definition re-created in a test matches one declared in production code.

### Lenient Creation

`CreateLenient` bypasses parameter type validation. Parameters are converted to strings: `IFormattable` values with the invariant culture, other values with their own `ToString()`, and `null` becomes an empty string.

```c#
// Scenario: bridging with external validation systems that provide arbitrary error data
var externalError = externalService.Validate(input);
var message = ValidationMessage.CreateLenient(GenericErrorKey, externalError.Code, externalError.Detail);

// Scenario: when parameter types don't perfectly match the definition
var message = ValidationMessage.CreateLenient(AmountErrorKey, someUntypedValue);
```

**Use CreateLenient when:** you're integrating with external systems or working with dynamic data where strict type validation would be impractical. Prefer `Create` for your own code — it catches type mismatches at runtime.

### Raw Parameters

`RawParameters` gives you the original typed values before string formatting:

```c#
var AmountKey = ValidationKeyDefinition.Create("payment.amount.exceeded")
    .WithDecimalParameter("amount")
    .WithDecimalParameter("limit");

var message = ValidationMessage.Create(AmountKey, new object[] { 150.00m, 100.00m });

message.Parameters;    // ["150.00", "100.00"] — formatted strings, invariant culture
message.RawParameters; // [150.00m, 100.00m]  — original decimal values

// Scenario: programmatically inspect error parameters for retry logic
if (message.RawParameters is [decimal attempted, decimal limit])
{
    logger.LogWarning("Payment of {Amount} exceeded limit of {Limit}", attempted, limit);
}
```

**Use RawParameters when:** you need to programmatically inspect or transform parameter values (not just display them).

### Sensitive Parameters

Mark a parameter sensitive when its value must not reach exception text, logs or audit trails: a URL with
credentials, a token fragment, user content. Call `WithSensitiveParameter(name)` after the builder that
declares the parameter, or `WithSensitiveParameters()` to mark every parameter:

```c#
var FeedUnreachable = ValidationKeyDefinition.Create("Feed.Unreachable")
    .WithUriParameter("url")
    .WithIntParameter("attempts")
    .WithSensitiveParameter("url");

var TokenRejected = ValidationKeyDefinition.Create("Auth.TokenRejected")
    .WithSensitiveParameters()        // every parameter, also the ones declared after it
    .WithStringParameter("token");

var failure = Result.Error(FeedUnreachable, new object[] { new Uri("https://admin:s3cr3t@feeds.example.com/rss"), 3 });

failure.ToStringWithParameters();                // "ValidationKey: Feed.Unreachable Parameters: ***, 3"
new ResultException(failure).Message;            // the same text
failure.ValidationMessages[0].Parameters;        // ["https://admin:s3cr3t@feeds.example.com/rss", "3"]
failure.ValidationMessages[0].RedactedParameters; // ["***", "3"]
```

- `MapToErrorMessage()`, and through it `ResultException.Message` and `ToStringWithParameters()`, show
  `ValidationParameter.RedactedValue` (`"***"`) in place of the value. `ToString()` shows keys only, as before.
- `Parameters`, `NamedParameters` and `RawParameters` keep the real value, so a translator still receives
  it and a message shown to the caller can include it when the key's author writes it into the template.
- `RedactedParameters` and `RedactedNamedParameters` are the redacted forms. Use them when you write
  parameters to a log yourself.
- A result serialized with `System.Text.Json` writes the redacted forms under `Parameters`, `RawParameters`,
  `NamedParameters` and `Field`, with reflection and with a source-generated context alike. See
  [Serializing a result](Result-Types.md#serializing-a-result).
- An unknown name throws `ArgumentException` when the key is built, so a typo fails at startup rather than
  leaking. The marks survive later `WithFieldName`, `WithMetadata`, `WithHttpStatusCode` and
  `With…Parameter` calls.
- With `WithSensitiveParameters()`, a lenient message's surplus values are redacted too.
- A key that marks nothing renders exactly as before.
- Building the parameter by hand: `new ValidationParameter("url", ParameterType.Uri, null, isSensitive: true)`.

**Use sensitive parameters when:** a value is useful to the translated message but must not end up in logs.
In ASP.NET Core the `validation[].parameters` extension redacts it too (see
[ASP.NET Core](#aspnet-core-jvresultutilitiesaspnetcore)).

### Problem Codes and Response Headers

Status is not the only HTTP fact a key can carry. Three more helpers store well-known metadata next to the
key, so no second table keyed on the key string is needed:

```c#
private static readonly ValidationKeyDefinition RateLimitedKey =
    ValidationKeyDefinition.Create("api.rate.limited")
    .WithIntParameter("limit")
    .WithHttpStatusCode((HttpStatusCode)429)
    .WithRetryAfter(TimeSpan.FromSeconds(30))                        // Retry-After: 30
    .WithProblemCode("rate_limited")                                 // "code": "rate_limited"
    .WithResponseHeader("X-RateLimit-Policy", "per-user")            // a fixed value
    .WithResponseHeader("X-RateLimit-Limit",                         // computed per message
        m => m.NamedParameters["limit"]?.ToString() ?? "0");

RateLimitedKey.GetProblemCode();                                    // "rate_limited"
RateLimitedKey.GetRetryAfter();                                     // 00:00:30
RateLimitedKey.GetResponseHeaders();                                // the two declared headers

ValidationMessage.Create(RateLimitedKey, 100).ResolveResponseHeaders();
// [X-RateLimit-Policy: per-user, X-RateLimit-Limit: 100, Retry-After: 30]
```

- `WithProblemCode(code)` stores a stable code a client branches on instead of the translated text. Read it
  with `TryGetProblemCode` / `GetProblemCode` on the key or on a message.
- `WithResponseHeader(name, value)` takes a fixed value or a `Func<ValidationMessage, string>`. The delegate
  stays in process and needs no reflection, so it is safe under Native AOT. It sees the real parameter
  values, sensitive ones included, so do not echo a sensitive parameter into a header. The name must be an
  RFC 9110 token and a fixed value cannot contain CR, LF or NUL; both are checked when you declare the
  header. A computed value is checked when it is rendered. Declaring a name again, in any case, replaces
  the earlier value in its place.
- `WithRetryAfter(delay)` sends `Retry-After` in delay-seconds, rounded up to the next whole second
  (1.2 s → `2`), so a client never retries early. `TimeSpan.Zero` sends `0`; a negative delay throws
  `ArgumentOutOfRangeException`. It replaces a `Retry-After` declared with `WithResponseHeader`.
- `message.ResolveResponseHeaders()` renders every declared header for one message, then `Retry-After`.
- Like the status, the entries survive every later `With…` call, in either order. They live under
  `ValidationKeyMetadata.ProblemCode`, `ValidationKeyMetadata.ResponseHeaders` and
  `ValidationKeyMetadata.RetryAfter`.

The core never writes a response. The ASP.NET Core package writes the code and the headers of the message
that decided the status; see [Problem codes, headers, extensions and enrichers](#problem-codes-headers-extensions-and-enrichers).

### Enum-like Parameters

`WithEnumParameter(name)` accepts any `System.Enum` value and nothing else. `WithEnumParameter<TEnum>(name)`
accepts instances of `TEnum` only: an enum, or an enum-like class such as a smart enum whose `ToString()`
names the value. The text in `Parameters` is that `ToString()`.

```c#
var wrongState = ValidationKeyDefinition.Create("order.wrong.state").WithEnumParameter<OrderState>("state");

var text = ValidationMessage.Create(wrongState, OrderState.Shipped).Parameters;   // ["Shipped"]
ValidationMessage.Create(wrongState, "Shipped");   // throws ArgumentException: a string is not an OrderState

public sealed class OrderState
{
    public static readonly OrderState Shipped = new("Shipped");
    private OrderState(string name) => Name = name;
    public string Name { get; }
    public override string ToString() => Name;
}
```

A declared type is required on purpose. A rule such as "any value with a meaningful `ToString()`" would also
accept a record or an anonymous object, and a one-parameter key would then take `new { state = … }` as the
value itself instead of reading its `state` property. A typed enum parameter also rejects a value of another
enum type, which the untyped one accepts.

- `WithSensitiveParameter(name)` and `WithSensitiveParameters()` keep the declared type. By hand:
  `new ValidationParameter("state", typeof(OrderState), null, isSensitive: true)`.
- `ValidationParameter.EnumType` is not serialized, so a serialized failed result keeps its shape.

---

## Validation Pipeline

### Sync Rules

Build a pipeline of validation rules and execute them all against an object:

```c#
// Scenario: validate a user registration request
var NameTooShortKey = ValidationKeyDefinition.Create("user.name.too.short")
    .WithIntParameter("length")
    .WithIntParameter("minimum");

var EmailInvalidKey = ValidationKeyDefinition.Create("user.email.invalid")
    .WithStringParameter("email");

var pipeline = new ValidationPipeline<RegistrationRequest>()
    .AddRule(req => req.Name.Length >= 3
        ? Result.Ok()
        : Result.Error(NameTooShortKey, new object[] { req.Name.Length, 3 }))
    .AddRule(req => IsValidEmail(req.Email)
        ? Result.Ok()
        : Result.Error(EmailInvalidKey, req.Email));

Result<RegistrationRequest> result = pipeline.Validate(request);

if (result.IsSuccessful)
{
    // All rules passed — result.Value is the validated request
    var user = CreateUser(result.Value);
}
else
{
    // result.ValidationMessages contains ALL failed rules
    return BadRequest(result.ValidationMessages);
}
```

### Async Rules

Mix sync and async rules in the same pipeline. Async rules run concurrently by default.

```c#
// Scenario: validate against database and external service
var pipeline = new ValidationPipeline<RegistrationRequest>()
    .AddRule(req => req.Name.Length >= 3           // sync — fast checks first
        ? Result.Ok()
        : Result.Error(NameTooShortKey, new object[] { req.Name.Length, 3 }))
    .AddRule(async (req, ct) =>                    // async — database check, receives the token
    {
        var exists = await db.Users.AnyAsync(u => u.Email == req.Email, ct);
        return exists
            ? Result.Error(EmailTakenKey, req.Email)
            : Result.Ok();
    })
    .AddRule(async req =>                          // async — token-less rules still work
    {
        var isDisposable = await emailChecker.IsDisposableAsync(req.Email);
        return isDisposable
            ? Result.Error(DisposableEmailKey, req.Email)
            : Result.Ok();
    });

// Must use ValidateAsync when async rules are present; the token is optional
Result<RegistrationRequest> result = await pipeline.ValidateAsync(request, cancellationToken);
```

The same works on an `AbstractValidator<T>`: `MustAsync` has an overload whose predicate receives the token passed to `ValidateAsync`.

```c#
RuleFor(x => x.Email).MustAsync(async (email, ct) => !await users.ExistsAsync(email, ct));

var result = await validator.ValidateAsync(request, cancellationToken);
```

The pipeline checks the token before each async rule (before the batch when `ShortCircuit` is false). Once it is cancelled, `ValidateAsync` throws `OperationCanceledException` instead of returning a result; a rule cancelled mid-run usually surfaces as its subclass `TaskCanceledException`, so catch `OperationCanceledException`. A pipeline that has only sync rules ignores the token.

`ValidateAsync(value)` and `ValidateAsync(value, token)` are separate overloads, so `validator.ValidateAsync` still works as a method group: `items.TraverseAllAsync(validator.ValidateAsync)` binds to the token-less traversal and `items.TraverseAllAsync(validator.ValidateAsync, ct)` to the token-aware one.

**Gotcha:** `MustAsync(null)` no longer compiles; it is ambiguous between the two `MustAsync` overloads.

**Gotcha:** Calling `Validate()` (sync) when async rules are registered throws `InvalidOperationException`. Use `ValidateAsync()`.

### Short-Circuit Mode

Stop validation on the first failure instead of collecting all errors:

```c#
// Scenario: expensive validations — don't run the rest if basic checks fail
var pipeline = new ValidationPipeline<PaymentRequest> { ShortCircuit = true }
    .AddRule(req => req.Amount > 0                 // cheap check
        ? Result.Ok()
        : Result.Error(InvalidAmountKey, req.Amount))
    .AddRule(req =>                                // medium cost
    {
        var account = GetAccount(req.AccountId);
        return account.Balance >= req.Amount
            ? Result.Ok()
            : Result.Error(InsufficientFundsKey, new object[] { req.Amount, account.Balance });
    })
    .AddRule(async req =>                          // expensive — external fraud check
    {
        var score = await fraudService.ScoreAsync(req);
        return score < 0.8
            ? Result.Ok()
            : Result.Error(FraudSuspectedKey, score);
    });

// If Amount <= 0, the balance check and fraud check are never executed
var result = await pipeline.ValidateAsync(request);
```

**Use ShortCircuit when:** later rules are expensive, or earlier failures make later checks meaningless (e.g., don't check uniqueness if the format is invalid).

---

## Exception Bridging

Bridge between Result-based code and exception-based code:

```c#
// Throw if a result is a failure
Result<User> user = GetUser(userId);
user.ThrowIfFailure(); // throws ResultException carrying all validation messages

// ResultException sets Exception.Message with a summary of all errors
try
{
    GetUser(userId).ThrowIfFailure();
}
catch (ResultException ex)
{
    // ex.Message contains: "ValidationKey: user.not.found Parameters: user-123"
    // ex.ValidationMessages is the materialised list of original validation messages
    // ex.Keys is ["user.not.found"] — handy for structured logging without re-deriving it
    logger.LogWarning("Request rejected: {Keys}", ex.Keys);
}

// Construct exceptions directly
var exception = new ResultException(result);            // from a Result
var exception = new ResultException(validationMessage); // from a single message
var exception = new ResultException(validationKey);     // from a key definition
```

There is one exception type, `ResultException`, for both `Result` and `Result<T>`; `ThrowIfFailure<T>()` throws it with the failed result's messages and drops the (absent) value.

**Use exception bridging when:** you need to interop with code that expects exceptions (middleware, third-party libraries, top-level error handlers). Prefer staying in the Result world for your own code.

### Logging a Failure's Keys

Every `Result` and `Result<T>` has `Keys`: the translation keys of its messages, in order, as an `IReadOnlyList<string>`. It is the same list as `ResultException.Keys`, and it is empty on success. Pass it to a `{Keys}` placeholder and a structured logger records a list, not a joined string:

```c#
Result result = await syncService.RunAsync(ct);
if (result.IsFailure)
    logger.LogWarning("Sync failed: {Keys}", result.Keys);   // Keys = ["Sync.Timeout", "Sync.Conflict"]
```

You do not have to throw first, or write `string.Join("; ", result.ValidationMessages.Select(m => m.TranslationKey))`.

### Ending a Method with a Failure

`ThrowIfFailure()` throws only on failure, so the compiler cannot know the method ends there. A non-void method that calls it last fails with `CS0161: not all code paths return a value`. Write `throw failure.ToException();` instead. `ToException()` returns the `ResultException` that `ThrowIfFailure()` would throw, and the `throw` statement ends the method:

```c#
public User Load(Guid id)
{
    Result<User> user = repository.Find(id);
    if (user.IsSuccessful) return user.Value;
    throw user.ToException();      // no dead `return null;` or UnreachableException after it
}
```

`Throw()` throws that same exception and is marked `[DoesNotReturn]`. Nullable analysis therefore treats the code after it as unreachable:

```c#
public int NameLength(string? name, Result failure)
{
    if (name is null) failure.Throw();
    return name.Length;            // no CS8602: the compiler knows name is not null here
}
```

The C# compiler's reachability and definite-assignment rules ignore `[DoesNotReturn]`. A non-void method that ends with `failure.Throw();` still fails with CS0161, so end it with `throw failure.ToException();`.

Both members take any `ResultType` and require a failed result. A successful result throws `InvalidOperationException`, because it has no messages to throw. `Throw()` throws it too, because a `[DoesNotReturn]` method never returns. To throw only on failure, call `ThrowIfFailure()`.

### Extensions on a Thrown Failure

A `ResultException` can carry extra members for the problem body, such as a readiness report next to a
503. `ResultException.Extensions` is an `IReadOnlyDictionary<string, object?>`, empty unless you add some:

```c#
var readiness = await health.CheckAsync(ct);
check.ThrowIfFailure(new { readiness });                       // body gets "readiness": { … }

throw failure.ToException()
    .WithExtension("readiness", readiness)
    .WithExtension("retryable", true);

check.ThrowIfFailure(new Dictionary<string, object?> { ["readiness"] = readiness });
```

- `ThrowIfFailure(extensions)` works on `Result` and `Result<T>`, and only throws on failure; on success
  it reads nothing. An anonymous object's properties are read from its static type, which the trimmer
  keeps, so the call is safe under Native AOT, like `Result.Error(key, new { id })`. A
  `string`-to-`object` dictionary is copied entry by entry; any other collection or a string throws
  `ArgumentException`.
- `WithExtension(name, value)` and `WithExtensions(dictionary)` return a new exception with the same
  messages and `Message`, and leave the original unchanged. A name added again replaces the earlier value.
  Call them before you throw: the new exception has no stack trace until it is thrown.
- `new ResultException(messages, extensions)` builds one directly. The other constructors are unchanged.
- An extension cannot take a name the problem body writes itself: `type`, `title`, `status`, `detail`,
  `instance`, `traceId`, `requestId`, `errors`, `validation` or `code`, in any case
  (`ResultException.ReservedExtensionNames`). Such a name throws `ArgumentException` where the exception
  is made, so the mistake shows at the throw site and never silently loses a member.
- Under Native AOT, add each extension value's type to the app's `JsonSerializerContext`.

---

## ASP.NET Core (JV.ResultUtilities.AspNetCore)

A separate package turns `ThrowIfFailure()` into an HTTP answer:

```c#
builder.Services.AddLocalization();                                        // IStringLocalizer<Messages> over .resx
builder.Services.AddResultProblemDetails<StringLocalizerResultMessageTranslator<Messages>>();  // handler + ProblemDetails
builder.Services.AddResultValidation(typeof(Program).Assembly);            // AbstractValidator<T> as a filter
app.UseRequestLocalization("en", "nl");                                    // before UseExceptionHandler
app.UseExceptionHandler();
```

In a trimmed or Native AOT app, register each validator with `AddResultValidator<TValidator>()`. The assembly scan reflects over every type and is marked `[RequiresUnreferencedCode]`.

- `WithHttpStatus(404)` on a key makes every failure carrying it a 404; `options.MapStatus(key, code)`
  does the same for keys you do not own. Mixed statuses follow the core's rule: the highest
  `WithHttpStatusPriority` first, then the highest status. See
  [Choosing one status for several messages](#choosing-one-status-for-several-messages).
- The body is RFC 9457 `application/problem+json` with `detail` (translated messages joined), `errors`
  (field → messages, ASP.NET's own shape) and `validation` (key, field, message, named parameters).
- By default only `ResultException` is handled; other exceptions stay with the framework's default
  handling. `HandleUnexpectedExceptions` and `MapException<T>()` answer them with the same body shape
  instead ([Unexpected exceptions and failure observers](#unexpected-exceptions-and-failure-observers)).
  Either way no exception message ever leaks through this package.
- A client that does not accept JSON, such as a browser sending `Accept: text/html`, gets the key's
  status (400, 404, …) with an empty body, and nothing is logged as an unhandled error. Register an
  `IProblemDetailsWriter` for its media type to send it a body.
- `IResultMessageTranslator` is the one interface that translates keys. For `.resx` files, register the
  shipped `StringLocalizerResultMessageTranslator<TResource>`; for another source, implement the interface.
- A parameter the key marks sensitive ([Sensitive Parameters](#sensitive-parameters)) shows as `***` in
  `validation[].parameters`, in `KeyWithParametersResultMessageTranslator`'s text and in the hub filter's
  key part. The handler's log line carries keys only, and the exception it may log is redacted. A real
  translator still receives the value, so `detail` shows it where its template asks for it.

Minimal API endpoints get the same validation and the same body without an exception:

```c#
var users = app.MapGroup("/users").WithResultValidation();   // validators run before each handler

users.MapGet("/{id:guid}", async (Guid id, IUserService service, CancellationToken ct) =>
{
    var result = await service.GetAsync(id, ct);
    return result.IsSuccessful ? Results.Ok(result.Value) : result.ToProblemResult();
});
```

- `WithResultValidation()` works on one endpoint or a route group. It runs the registered `IValidator`
  for each argument whose type has one, with `HttpContext.RequestAborted`, and answers the first failure
  with the problem body. The handler does not run. Validators come from the request scope, so scoped
  validators work; MVC's `ValidateModelFilter` still uses singletons.
- `ToProblemResult()` returns a `ResultProblemHttpResult`, which fits a `Results<Ok<T>, ResultProblemHttpResult>`
  union. It throws `InvalidOperationException` for a successful result.
- The exception handler, the endpoint filter and `ToProblemResult()` all build the body in
  `ResultProblemDetailsFactory`, so a client that accepts JSON gets the same body from all three. The new
  paths log under the factory's category, pass no exception to `CustomizeProblemDetails`, and write JSON
  even when `Accept` excludes it, where the exception handler writes no body.
- Under Native AOT, add enum parameter types to the app's `JsonSerializerContext`; the package's own
  context covers the other parameter types.

The body's `traceId` is the 32-hex W3C trace id of the current `Activity`, the value your logs and trace
backend index on, or the request id when no `Activity` is current:

```c#
builder.Services.AddResultProblemDetails(options =>
{
    options.TraceIdFormat = ResultTraceIdFormat.TraceParent;   // "00-<trace>-<span>-01" instead
    options.TraceIdResponseHeader = "X-Trace-Id";               // same value as a response header
});
```

- ASP.NET Core's default problem writer replaces `traceId` with the `traceparent`. `AddResultProblemDetails`
  puts the package's value back in a step it chains in front of your own `CustomizeProblemDetails`, so
  your callback still runs, last. The framework's own 500 bodies keep the `traceparent`.
- Set the header through `TraceIdResponseHeader`, not a middleware: `UseExceptionHandler` clears the
  response headers before the handler runs.

Controllers and SignalR hubs get the same answer without a hand-built body:

```c#
// Controller: the thrown body, returned
return result.IsSuccessful ? Ok(result.Value) : this.ResultProblem(result);

// Hubs: a thrown ResultException reaches the client as a HubException with the translated messages
builder.Services.AddSignalR().AddResultHubFilter();
```

- `this.ResultProblem(result)` returns an `ObjectResult` with the status and body the exception handler
  writes for the same failure. `this.ResultProblem(result, statusCode: 409)` overrides the status.
- Without `AddResultHubFilter()`, the hub client receives SignalR's generic
  `An unexpected error occurred invoking 'X' on the server.` With it, the message carries the translated
  text only; `ErrorFormat` adds keys or parameters.
- Every path builds its body with the registered `IResultProblemDetailsFactory`. Register your own to
  change the body everywhere at once, or inject it to build a body yourself:
  `factory.Create(httpContext, result, statusCode: 410)`.
- A host without translations registers `AddResultProblemDetails<KeyWithParametersResultMessageTranslator>()`,
  and `detail` reads `User.NotFound (3f2c…)` instead of `User.NotFound`.
- Call `UseRequestLocalization` before `UseExceptionHandler`. The handler translates after the pipeline
  has unwound, so a later `UseRequestLocalization` leaves `detail` in the default culture.
- Code outside the handler (a health endpoint, a hub, a controller hint) translates with the handler's
  rules through extension methods on `IResultMessageTranslator`: `Describe(failure)` equals the `detail` of
  every answer path for the same failure, `TryTranslate(message, out var text)` returns `false` when no
  resource exists, and `Translate(key, parameters)` builds the message for you.

```c#
app.MapGet("/users/{id:guid}/status", async (Guid id, IUserService users, IResultMessageTranslator translator, CancellationToken ct) =>
{
    var result = await users.GetAsync(id, ct);
    return result.IsSuccessful ? "active" : translator.Describe(result);   // the handler's detail, as text
});
```

See the package README for the full body and options, and its Translation section for the translator's
lookup order and options.

### Choosing one status for several messages

The handler gives each message a status: the one its key declares, else `options.MapStatus`, else
`options.DefaultStatusCode` (400). It then picks the response status with the first of these that applies:

1. `options.MessageStatusSelector`, which sees each message paired with its status.
2. `options.StatusSelector`, which sees the statuses only.
3. The default rule, the same one `result.GetHttpStatusCode()` applies, with one tier added on top:
   1. the key listed first in `options.StatusPrecedence(...)`;
   2. then the highest `WithHttpStatusPriority` (0 when a key declares none);
   3. then the highest status.

An explicit status, `this.ResultProblem(result, statusCode: 409)` or `factory.Create(httpContext, result, statusCode: 410)`,
wins over all three.

```c#
builder.Services.AddResultProblemDetails(options =>
{
    options.MapStatus(LegacyKeys.Locked, 423);                        // keys you do not own
    options.MapStatus(LegacyKeys.RateLimited, 429);
    options.StatusPrecedence(LegacyKeys.RateLimited, LegacyKeys.Locked); // first listed wins

    // Or decide yourself, per key, and fall back to the default rule:
    options.MessageStatusSelector = messages =>
        messages.Any(m => m.Message.KeyDefinition.Key == LegacyKeys.Locked.Key)
            ? StatusCodes.Status423Locked
            : HttpStatusSelection.SelectStatus(messages);
});
```

- `StatusPrecedence` ranks the listed keys above every other key, whatever the keys' own priorities say.
  Keys you do not list keep their priority, below the listed ones. Calling it again appends; a key
  already listed keeps its place. It matches on the key name, so a copy of the key with more parameters
  still counts.
- `MessageStatusSelector` wins over `StatusSelector` when both are set. `HttpStatusSelection.SelectStatus(messages)`
  inside a selector applies priorities and statuses but not `StatusPrecedence`.

For the same failure, the handler answers `result.GetHttpStatusCode()`, or `DefaultStatusCode` when that
is `null`. With the default options:

| Messages' statuses | `result.GetHttpStatusCode()` | Handler |
|---|---|---|
| 404 + 409 | 409 | 409 |
| 404 (priority 1) + 409 | 404 | 404 |
| 404 + 409 (priority −1) | 404 | 404 |
| 404 (priority 1) + 503 | 404 | 404 |
| 409 + 503 | 503 | 503 |
| 404 + a key without a status | 404 | 404 |
| a key without a status only | `null` | 400 |

The two differ only where the handler sees something the core does not:

- Its options: `MapStatus`, `StatusPrecedence`, a selector, or a `DefaultStatusCode` other than 400.
- A message whose key declares no status. The core leaves it out. The handler counts it at
  `DefaultStatusCode`, so it decides the status when it outranks the declared ones: a priority on a key
  without a status, a negative priority on every declared key, or, when no declared key has a positive
  priority, a `DefaultStatusCode` above the status the core picks (`DefaultStatusCode = 422` with a 404).

Earlier versions of the handler used a different rule: all equal → that status; any 5xx → the highest;
otherwise `DefaultStatusCode`. A failure with a 404 and a 409, or with a 404 and a key without a
status, answered 400. It now answers 409 and 404.

### Runtime fields in `errors` and `validation`

The body groups `errors` by each message's `Field`, and `validation[].field` carries it
([Field Names](#field-names)). Two messages of one key with different runtime fields get two `errors`
entries:

```c#
var failure = Result.Create([
    ValidationMessage.Create(TagInvalid, "tags[2]", "x y"),
    ValidationMessage.Create(TagInvalid, "tags[5]", ""),
]);
```

```json
"errors":     { "tags[2]": ["…"], "tags[5]": ["…"] },
"validation": [{ "key": "tag.invalid", "field": "tags[2]", … }, { "key": "tag.invalid", "field": "tags[5]", … }]
```

A message with no field goes under `options.UnnamedFieldKey` (`""`), with `"field": null`, as before. Keys
with only a static `FieldName` give the same body as in 11.0.0.

To send JSON pointers instead of names, set `FieldFormat`:

```c#
builder.Services.AddResultProblemDetails(options => options.FieldFormat = ResultFieldFormat.JsonPointer);
```

- `ResultFieldFormat.Name`, the default, writes the field as the message carries it.
- `ResultFieldFormat.JsonPointer` writes `FieldPath.ToJsonPointer(field)`, so `tags[2]` becomes `/tags/2`
  and `email` becomes `/email`. A field that starts with `/` stays as it is. `UnnamedFieldKey` is never
  converted.
- A sensitive field parameter shows as `***` in both formats.
- `options.RenderField(message)` returns the field the body shows for one message.

### Problem codes, headers, extensions and enrichers

The package writes what a key declares ([Problem Codes and Response Headers](#problem-codes-and-response-headers))
and what a thrown failure carries ([Extensions on a Thrown Failure](#extensions-on-a-thrown-failure)) on
every answer path: the exception handler, `ToProblemResult()`, `WithResultValidation()` and
`ResultProblem()`. For `RateLimitedKey` above:

```http
HTTP/1.1 429 Too Many Requests
Retry-After: 30
X-RateLimit-Policy: per-user

{ "status": 429, "code": "rate_limited", …,
  "validation": [{ "key": "api.rate.limited", "field": null, "message": "…", "parameters": { "limit": 100 }, "code": "rate_limited" }] }
```

- The top-level `code` and the headers come from the message that decided the status,
  `options.SelectMessage(messages, status)`: with the default rule, the winner of `StatusPrecedence`, then
  `WithHttpStatusPriority`, then the highest status. With a custom selector, it is the best-ranked message
  that answers the chosen status; with an explicit status (`ResultProblem(result, 422)`), the message the
  keys select. Headers of the other messages are not sent: one response, one deciding message.
- Each `validation` entry carries its own key's `code`. Both `code` members are left out when the key
  declares none, so a body without codes is unchanged.
- The headers are on the empty-body answer to `Accept: text/html` too.
- The handler copies `ResultException.Extensions` into the body. An extension never replaces a member the
  factory wrote.

For anything metadata cannot say, register an `IResultProblemDetailsEnricher`:

```c#
public sealed class TenantEnricher(ITenantContext tenant) : IResultProblemDetailsEnricher
{
    public ValueTask EnrichAsync(ResultProblemEnrichmentContext context, CancellationToken cancellationToken)
    {
        context.ProblemDetails.Extensions["tenant"] = tenant.Id;
        return ValueTask.CompletedTask;
    }
}

builder.Services.AddResultProblemDetailsEnricher<TenantEnricher>();   // scoped by default
```

- Every registered enricher runs once per answered failure, in registration order, on the thrown and the
  returned paths. Enrichers come from `HttpContext.RequestServices`, so a scoped enricher works.
- The context carries `HttpContext`, `Failure`, `Exception` (the thrown `ResultException`, `null` when the
  failure was returned), `ProblemDetails` and `SelectedMessage`.
- An enricher runs after the declared headers are set and before the status and body are written, so it
  can change the body, the status and the headers.
- `IResultProblemDetailsFactory.Create` and `ResultExceptionHandler.Build` stay synchronous and only build
  a body, so enrichers do not run there.

### Unexpected exceptions and failure observers

Opt in to answering every other exception with the shape of a Result problem, and observe every failure the
package answers:

```c#
builder.Services.AddResultProblemDetails(options =>
{
    options.HandleUnexpectedExceptions = true;          // default false: the framework's own 500
    options.UnexpectedExceptionStatus = 500;            // default 500
    options.UnexpectedExceptionLogLevel = LogLevel.Error;
    options.MapException<ApplicationException>(400);    // a fixed status, with or without the option above
});
builder.Services.AddResultFailureObserver<AuditObserver>();   // scoped by default
```

```c#
public sealed class AuditObserver(ILogger<AuditObserver> logger) : IResultFailureObserver
{
    public ValueTask OnFailureAsync(ResultFailureContext context, CancellationToken cancellationToken)
    {
        logger.LogInformation("Audit {Kind} {Status} {ExceptionType} {TraceId}", context.Kind, context.ProblemDetails.Status,
            context.Exception?.GetType().FullName, context.ProblemDetails.Extensions["traceId"]);
        return ValueTask.CompletedTask;
    }
}
```

- `throw new InvalidOperationException("secret")` answers a 500 with `type`, `title`, `status`, `instance`,
  `traceId` and `requestId`, and no `detail`: the message never reaches the client. The handler logs the
  exception at `UnexpectedExceptionLogLevel` with the trace id and the `traceparent`; `UseExceptionHandler`
  logs nothing for an exception a handler answered.
- `MapException<T>(status)` matches `T` and its subclasses; the most derived mapped type wins. A
  `ResultException` keeps its keys' status, a `BadHttpRequestException` keeps its own, and a client abort is
  never answered (the middleware sets 499 first). An exception answered below 500 logs at
  `ValidationFailureLogLevel`.
- Enrichers run for Result failures only. `CustomizeProblemDetails` runs for every answer.
- Every observer runs once per answered failure, in registration order, after the response is written: a
  thrown or returned Result failure (`ResultFailure`), a mapped exception (`MappedException`) and an opted-in
  unexpected one (`UnexpectedException`). It sees the final body, after the enrichers and
  `CustomizeProblemDetails`. `Exception` is `null` on the returned paths, and `Failure` is `null` for an
  exception.
- An observer that throws is logged at `Error` and the next one still runs: a failed audit write never turns
  a 400 into a 500.

With every option off and no observer registered, nothing changes: a non-Result exception gets the
framework's 500, with the `traceparent` as `traceId` and no `instance` or `requestId`.

### OpenAPI problem responses and problem types

The `JV.ResultUtilities.AspNetCore.OpenApi` package documents error responses as the body the package writes:

```c#
builder.Services.AddOpenApi();
builder.Services.AddResultProblemDetailsOpenApi();   // every document, before or after AddOpenApi
app.MapOpenApi();
```

- A 4xx or 5xx response without a body type (`[ProducesResponseType(404)]`, `.Produces(404)`) or with the plain
  `ProblemDetails` (`.ProducesProblem(404)`) becomes `application/problem+json` with the `ResultProblemDetails`
  schema: `errors`, `validation` (`key`, `field`, `message`, `parameters`, `code`), `code`, `traceId` and
  `requestId`. Generated clients can then read the structured errors.
- A response that declares any other type, `HttpValidationProblemDetails` included, keeps its schema.
- It is a separate package so that only apps using `Microsoft.AspNetCore.OpenApi` take that dependency. The
  document also generates under Native AOT.

`ResultProblemTypes.For(status)` is the `type` table every body of the package uses, public so you can build a
matching problem by hand. It agrees with ASP.NET Core on every status the framework types, and adds 423:

```c#
var problem = new ProblemDetails { Status = 422, Type = ResultProblemTypes.For(422) };
// https://tools.ietf.org/html/rfc4918#section-11.2, as Results.Problem(statusCode: 422) writes
```

A status the table does not cover gets `ResultProblemTypes.AboutBlank`.

## Async Pipelines

Combine all features into async pipelines for real-world service methods:

```c#
// Scenario: full order processing pipeline
public async Task<IActionResult> PlaceOrder([FromBody] OrderRequest request)
{
    // Step 1: Validate the request
    var pipeline = new ValidationPipeline<OrderRequest> { ShortCircuit = true }
        .AddRule(req => req.Items.Any()
            ? Result.Ok()
            : Result.Error(EmptyCartKey))
        .AddRule(async req =>
        {
            var inStock = await inventory.CheckAllAsync(req.Items);
            return inStock ? Result.Ok() : Result.Error(OutOfStockKey);
        });

    var validationResult = await pipeline.ValidateAsync(request);

    // Step 2: Process through functional chain
    return await validationResult
        .MapAsync(async req => await pricingService.CalculateTotalAsync(req))
        .BindAsync(async total => await paymentService.ChargeAsync(request.PaymentMethod, total))
        .DoAsync(async charge => await eventBus.PublishAsync(new PaymentProcessedEvent(charge.Id)))
        .BindAsync(async charge => await orderService.CreateAsync(request, charge))
        .DoAsync(async order => await emailService.SendConfirmationAsync(order))
        .MatchAsync(
            onSuccess: order => (IActionResult)Ok(new { orderId = order.Id, status = "confirmed" }),
            onFailure: errors => BadRequest(new { errors = errors.Select(e => e.MapToErrorMessage()) })
        );
}

// Scenario: batch import with partial success reporting
public async Task<IActionResult> ImportProducts([FromBody] ProductImportRequest[] products)
{
    var (imported, errors) = await products.TraversePartialWithErrorsAsync(async product =>
    {
        var validated = validateProduct.Validate(product);
        if (validated.IsFailure)
            return validated.Cast<ImportedProduct>();

        return await importService.ImportAsync(validated.Value);
    });

    return Ok(new
    {
        imported = imported.Value.Count(),
        failed = errors.Count(),
        errors = errors.Select(e => e.MapToErrorMessage())
    });
}
```

### Passing a cancellation token

Every async extension that takes a delegate (`MapAsync`, `BindAsync`, `DoAsync`, `MatchAsync`, `TraverseAllAsync`, `TraverseAllParallelAsync`, `TraversePartialWithErrorsAsync`, `TraversePartialWithErrorsParallelAsync`) has a token-aware overload. Give the delegate a second `ct` parameter and pass the token as the last argument:

```c#
public async Task<IActionResult> PlaceOrder([FromBody] OrderRequest request, CancellationToken ct)
{
    var validationResult = await pipeline.ValidateAsync(request, ct);

    return await validationResult
        .MapAsync((req, ct) => pricingService.CalculateTotalAsync(req, ct), ct)
        .BindAsync((total, ct) => paymentService.ChargeAsync(request.PaymentMethod, total, ct), ct)
        .DoAsync((charge, ct) => eventBus.PublishAsync(new PaymentProcessedEvent(charge.Id), ct), ct)
        .MatchAsync(
            onSuccess: charge => (IActionResult)Ok(new { chargeId = charge.Id }),
            onFailure: errors => BadRequest(new { errors = errors.Select(e => e.MapToErrorMessage()) })
        );
}

var imported = await products.TraverseAllAsync((product, ct) => importService.ImportAsync(product, ct), ct);
```

- The token is required on these overloads. A one-parameter lambda (`x => ...`) always binds to the token-less overload, and a two-parameter lambda (`(x, ct) => ...`) always binds to the token-aware one.
- A cancelled token throws `OperationCanceledException` before the delegate would run. A delegate that honours the token mid-run usually throws its subclass `TaskCanceledException`. `TraverseAllAsync` and `TraversePartialWithErrorsAsync` check it before each item; the parallel variants check it once before starting the batch.
- A failed result still short-circuits: `MapAsync`, `BindAsync` and `DoAsync` return the failure without checking the token, because they run no delegate.
- `MatchAsync` with synchronous handlers, `MapSync` and `BindSync` run no async delegate and have no token overload.

### Performance

The packages ship with compiler-generated async state machines, not .NET 11 runtime async, because on .NET 11.0.0 runtime async saves nothing. A `MapAsync → BindAsync → DoAsync` chain over completed tasks allocated 456 B either way. The same chain with delegates that suspend, which is the case closest to real I/O, allocated 920 B with state machines and 1264 B with runtime async. `ValidateAsync` allocated 712 B with state machines and 752 B with runtime async, and 448 B either way in short-circuit mode. `TraverseAllAsync` allocated the same either way. Time differences were small, and most fell within the noise. The pull requests for issues #22 and #53 hold the full result tables.

To measure on your own machine, run:

```bash
dotnet run -c Release --project JV.ResultUtilities.Benchmarks -- --filter '*'
```

Each benchmark runs twice: against the library built with state machines (`StateMachine`, the baseline) and with runtime async (`RuntimeAsync`). To build the libraries with runtime async yourself, pass `-p:RuntimeAsync=true` to `dotnet build`, `dotnet test` or `dotnet pack`.

## Testing (JV.ResultUtilities.Testing)

A separate package holds the test code that consumers kept writing themselves. It depends on no test framework. A failed assertion throws `ResultAssertionException`, which xUnit, NUnit and MSTest all report as a failed test.

### Result Assertions

```c#
ResultAssert.Succeeded(result);
var user = ResultAssert.Succeeded(service.GetUser(id));                      // the value of a Result<T>
var message = ResultAssert.HasError(result, ValidationKeys.User.NameTooLong); // the first matching message
ResultAssert.FailedWithExactly(result, ValidationKeys.User.NameTooLong, ValidationKeys.User.EmailInvalid);
```

`Assert.True(result.HasError(key))` fails with `Expected: True, Actual: False`. A failed `ResultAssert` lists what the result carried:

```text
Expected a failed result with key 'User.EmailInvalid', but it failed with 1 message:
  - User.NameTooLong (Name: "a-very-long-name", MaxLength: 10)
```

`FailedWithExactly` ignores order but counts repeats, and names the `missing` and `unexpected` keys.

The message shows each message's field and parameters from `RedactedField` and `RedactedNamedParameters`, so a parameter marked with `WithSensitiveParameter` prints as `"***"` in test output.

**Use `ResultAssert` when:** a test checks which keys a result failed with. Use `HasError`'s returned message to assert on its parameters.

### Finding Every Key

```c#
var catalog = ValidationKeyCatalog.FromAssemblyClosure(typeof(ValidationKeys).Assembly);
```

The catalog reads every static field and static property of type `ValidationKeyDefinition`, public or not, in nested types too. It covers the root assembly and every assembly it references. It does not follow framework assemblies (signed with a Microsoft key). It scans only the assemblies that reference JV.ResultUtilities, so it needs no list of assembly prefixes. A reference that fails to load, or a static initializer that throws, lands in `catalog.Failures` instead of failing the scan. The scan uses reflection and is marked `[RequiresUnreferencedCode]`. `ValidationKeyCatalog.From(keys)` builds a catalog without reflection.

### Translation Coverage

```c#
var resources = ResxTranslationSource.FromDirectory("../../../../MyApi/Translations", "Translations");

TranslationCoverage.Verify(catalog, resources, [new CultureInfo("en"), new CultureInfo("nl")])
    .ThrowIfIncomplete();
```

The report covers four checks:

- A key no culture translates.
- A key one culture lacks.
- A resource no key uses.
- A resource whose `{n}` placeholders are not exactly `{0}` to `{count - 1}` for the key's parameters.

The last check catches a missing parameter in a test, before a user sees it at runtime. The lookup falls back from `nl-BE` to `nl` to the neutral resources, the way `ResourceManager` and `StringLocalizerResultMessageTranslator<TResource>` do. A gap that the translator's `DefaultCulture` would fill is still reported, because the reader would see another language. `ResxTranslationSource` parses the `.resx` XML directly. Implement `ITranslationSource` for translations kept elsewhere. The DemoApi's `TranslationTests` runs this check against its own `.resx` files.

See the [package README](JV.ResultUtilities.Testing/README.md) for every rule.
