# Validation-System

## Overview

The Validation Pipeline system provides a structured approach to building and executing complex validation scenarios. It
allows you to compose multiple validation rules into a single pipeline that can be executed against objects, collecting
all validation messages in a single operation.

## Core Components

### ValidationPipeline

The `ValidationPipeline<T>` class is the main component that orchestrates the validation process. It allows you to:

- Add multiple sync and async validation rules
- Execute all rules against an object (or stop on first failure with `ShortCircuit`)
- Collect and merge validation results
- Return a comprehensive validation result

## Basic Usage

### Creating a Validation Pipeline

```c#
var pipeline = new ValidationPipeline<User>()
    .AddRule(user => ValidateUsername(user))
    .AddRule(user => ValidateEmail(user))
    .AddRule(user => ValidateAge(user));
```

### Executing Validation

```c#
var result = pipeline.Validate(user);

if (result.IsSuccessful)
{
// All validations passed
    var validatedUser = result.Value;
}
else
{
// One or more validations failed
    var errors = result.ValidationMessages;
}
```

## Validation Rules

### Creating Individual Validation Rules

Validation rules are functions that take an object of type `T` and return a `Result`:

```c#
private static Result ValidateUsername(User user)
{
    if (string.IsNullOrWhiteSpace(user.Username))
    {
        return Result.Create(ValidationMessage.CreateError(UsernameRequiredKey));
    }
    
    if (user.Username.Length < 3)
    {
        return Result.Create(ValidationMessage.CreateError(UsernameInvalidKey, user.Username, 3));
    }
    
    return Result.CreateSuccess();
}
    
private static Result ValidateEmail(User user)
{
    if (string.IsNullOrWhiteSpace(user.Email))
    {
        return Result.Create(ValidationMessage.CreateError(EmailRequiredKey));
    }

    if (!IsValidEmail(user.Email))
    {
        return Result.Create(ValidationMessage.CreateError(EmailInvalidKey, user.Email));
    }
    
    return Result.CreateSuccess();
}
```

### Complex Validation Rules

Rules can contain complex logic and multiple validation checks:

```c#
private static Result ValidateUserProfile(User user)
{
    var messages = new List<ValidationMessage>();

    // Multiple related validations
    if (user.Age < 13)
    {
        messages.Add(ValidationMessage.CreateError(AgeMinimumKey, user.Age, 13));
    }
    
    if (user.Age < 18 && string.IsNullOrEmpty(user.ParentEmail))
    {
        messages.Add(ValidationMessage.CreateError(ParentEmailRequiredKey));
    }
    
    return messages.Any() 
        ? Result.Create(messages) 
        : Result.CreateSuccess();
}
```

## Validation Key Definitions

### Type-Safe Parameter Validation

The validation system uses `ValidationKeyDefinition` to ensure type-safe validation messages. It supports several ways to provide parameters: positional, named (via anonymous objects or dictionaries), and default values.

```c#
// Define keys with strongly-typed parameters and optional default values
private static readonly ValidationKeyDefinition UsernameInvalidKey = ValidationKeyDefinition
    .Create("user.username.invalid")
    .WithStringParameter("username")
    .WithIntParameter("minLength", 3); // Default value of 3

private static readonly ValidationKeyDefinition EmailInvalidKey = ValidationKeyDefinition
    .Create("user.email.invalid")
    .WithStringParameter("email");

private static readonly ValidationKeyDefinition AgeInvalidKey = ValidationKeyDefinition
    .Create("user.age.invalid")
    .WithIntParameter("age")
    .WithIntParameter("minAge", 18);

// Optionally associate a field name for mapping errors to form fields
private static readonly ValidationKeyDefinition NameRequiredKey = ValidationKeyDefinition
    .Create("user.name.required")
    .WithFieldName("name");
```

### Parameter Passing Options

When creating a `ValidationMessage` or a `Result.Error`, you can pass parameters in multiple ways:

#### 1. Positional Parameters (Array)
Parameters are matched by their order in the definition.

```c#
// Matches "username" and "minLength"
Result.Error(UsernameInvalidKey, new object[] { "jsmith", 5 });
```

#### 2. Named Parameters (Anonymous Object)
Parameters are matched by property names. Order does not matter.

```c#
// Matches by name
Result.Error(UsernameInvalidKey, new { minLength = 5, username = "jsmith" });
```

The library looks up the object's readable public properties once per type and caches that list. It still reads each value through reflection (`PropertyInfo.GetValue`) for every message, so only the property lookup is saved.

This call binds to the generic `Result.Error<TArgs>(key, TArgs)` (and `ValidationMessage.Create<TArgs>`), whose type parameter tells the trimmer to keep the anonymous type's properties. It is safe in a trimmed or Native AOT app. A parameters object typed as `object` binds to the `object` overload instead, which reads the runtime type and is marked `[RequiresUnreferencedCode]`. For a typed failure, write `Result<User>.Error(key, new { ... })` or `Result<User>.Error(key, id)`; `Result.Error<User>(key, ...)` takes `object` and warns. In `AbstractValidator<T>`, `WithMessage(key, x => new { ... })` binds to the generic `WithMessage<TArgs>`.

The generic overloads read the properties of the type the compiler sees, not the runtime type. That differs from 11.0 in three cases: a variable typed as a base class or interface that holds a derived instance (only the base type's properties are read; cast to `object` to read the runtime type), a generic helper of your own whose type argument is `object` (`T` has no properties; call `ValidationMessage.Create(key, (object?)x)` inside a non-generic helper instead, because a cast at the call site does not reach inside the helper), and an interface that inherits another interface (`GetProperties` omits the inherited interface's members; pass the concrete type). The resulting `ArgumentException` names the static and runtime types. A `null` literal passed to `ValidateParameters`, `FormatParameters` or `ResolveParameterValues` binds the `object` overload and warns in a trimmed app. See [Trimming and Native AOT](Features-Guide.md#trimming-and-native-aot).

#### 3. Named Parameters (Dictionary)
Useful when parameters are dynamically generated.

```c#
var params = new Dictionary<string, object> {
    { "username", "jsmith" },
    { "minLength", 5 }
};
Result.Error(UsernameInvalidKey, params);
```

#### 4. Default Values
If a parameter has a default value, it can be omitted when using named parameters.

```c#
// minLength will use its default value (3)
Result.Error(UsernameInvalidKey, new { username = "jsmith" });
```

#### 5. Single Value Passing
If a definition has only one parameter (or only one parameter without a default value), you can pass the value directly without an array or object.

```c#
// Automatically maps to "email" parameter
Result.Error(EmailInvalidKey, "invalid-email");

// Automatically maps to "username" because "minLength" has a default
Result.Error(UsernameInvalidKey, "jsmith");
```

#### 6. Other Enumerables
A `List<T>`, an array of a value type or any other enumerable that is not a `string`, an `object[]` or an `IDictionary<string, object>` is read in this order:

1. When it has one item per declared parameter, the items fill the parameters by position.
2. Otherwise, when the key has one target parameter (see single value passing) and that parameter accepts the enumerable as a whole, the enumerable fills it.
3. Otherwise, its public properties fill the parameters by name, as for an anonymous object.

`ValidateParameters`, `ResolveParameterValues`, `FormatParameters` and `ValidationMessage.Create` all make this decision the same way, so a value that `ValidateParameters` accepts never makes `Create` throw. An enumerable with a property named like the parameter resolves to that property:

```c#
var TooMany = ValidationKeyDefinition.Create("cart.tooMany").WithIntParameter("Count");

// Three items for one parameter, so the List's Count property fills "Count": Parameters is ["3"]
ValidationMessage.Create(TooMany, new List<int> { 1, 2, 3 });

// One item for one parameter, so the item fills "Count" by position: Parameters is ["7"]
ValidationMessage.Create(TooMany, new List<int> { 7 });
```

### Parameter Type Support

The system supports various parameter types:

```c#
var keyDefinition = ValidationKeyDefinition
    .Create("validation.complex")
    .WithStringParameter("name")
    .WithIntParameter("count")
    .WithBooleanParameter("isActive")
    .WithDateTimeParameter("createdAt")
    // careful here, it will validate that it is a correct email, 
    // so use string if you expect the email to be wrongly formed
    .WithEmailParameter("email")
    .WithUriParameter("website");
```

`WithPhoneNumberParameter` accepts a string of at least 8 characters that holds only the digits 0–9, `+`,
`-`, whitespace and parentheses, such as `"+32 470 12 34 56"` or `"(02) 123-4567"`. No digit is required,
so this is a character check, not a full phone-number check. Use a string parameter if you need to report a
malformed number. `WithEmailParameter` accepts a string that `System.Net.Mail.MailAddress` parses to exactly
the same address: `"a@b.com"` passes, `"John <a@b.com>"` and `"a@b.com "` fail.

`Parameters` formats numbers, dates and times with the invariant culture: `1.5m` is always `"1.5"`.
String input to numeric, date and time parameters must use the invariant format, such as `"1.5"` or
`"2026-12-08"`; a culture format such as `"25/12/2026"` makes `Create` throw. See
[Culture](Features-Guide.md#culture) for how to show localized numbers in a translation.

`WithEnumParameter(name)` accepts any enum value. `WithEnumParameter<TEnum>(name)` accepts instances of
`TEnum` only, which can also be an enum-like class such as a smart enum; its `ToString()` becomes the text. See
[Enum-like Parameters](Features-Guide.md#enum-like-parameters).

### Sensitive Parameters

Mark a parameter sensitive after the builder that declares it, or every parameter at once. The builders
themselves take no extra argument:

```c#
var feedUnreachable = ValidationKeyDefinition.Create("Feed.Unreachable")
    .WithUriParameter("url")
    .WithSensitiveParameter("url");    // throws ArgumentException for an undeclared name

var tokenRejected = ValidationKeyDefinition.Create("Auth.TokenRejected")
    .WithStringParameter("token")
    .WithSensitiveParameters();        // every parameter, including ones declared later
```

`MapToErrorMessage()`, `ResultException.Message` and `ToStringWithParameters()` then show `***`
(`ValidationParameter.RedactedValue`) for the value. `Parameters` and `NamedParameters` keep it for
translation. See [Sensitive Parameters](Features-Guide.md#sensitive-parameters).

### Runtime Fields

`WithFieldName` fixes the field per key. When the field is known only when the message is created, mark the
parameter that holds it, or attach the field to the message or result:

```c#
var tagInvalid = ValidationKeyDefinition.Create("Tag.Invalid")
    .WithStringParameter("path")
    .WithFieldParameter("path");       // throws ArgumentException for an undeclared name

var fromParameter = ValidationMessage.Create(tagInvalid, "tags[2]");                  // Field: "tags[2]"
var fromMessage = ValidationMessage.Create(EmailInvalidKey, "a@").AtField("contacts[0].email");
var fromResult = Result.Error(EmailInvalidKey, "a@").AtField("contacts[1].email");   // every message
```

`message.Field` takes the `AtField` field first, then the field parameter's value, then `FieldName`, and is
`null` when none is set. `FieldPath.ToJsonPointer` and `FieldPath.ToName` convert between `tags[2]` and
`/tags/2`. See [Field Names](Features-Guide.md#field-names).

## Validation Message Types

### Error Messages

Critical validation failures that prevent processing:

```c#
ValidationMessage.Create(UsernameInvalidKey, user.Username, 3);
```

### Lenient Creation

When you need to create a message without parameter type validation (e.g., for dynamic parameters or bridging with external systems), use `CreateLenient`. Parameters are converted to strings: `IFormattable` values with the invariant culture, other values with their own `ToString()`, and `null` becomes an empty string:

```c#
var message = ValidationMessage.CreateLenient(UsernameInvalidKey, "value1", 42, someObject);
```

### RawParameters

`ValidationMessage` exposes a `RawParameters` property that preserves the original typed parameter values before string formatting. This is useful when you need to programmatically inspect parameter values:

```c#
var message = ValidationMessage.Create(AgeInvalidKey, 15, 18);
// message.Parameters     -> ["15", "18"] (formatted strings)
// message.RawParameters  -> [15, 18]     (original typed values)
```

## Advanced Pipeline Patterns

### Conditional Validation Rules

```c#
var pipeline = new ValidationPipeline<User>()
    .AddRule(user => ValidateBasicInfo(user))
    .AddRule(user => user.IsAdmin ? ValidateAdminRights(user) : Result.CreateSuccess())
    .AddRule(user => user.Age < 18 ? ValidateMinorRequirements(user) : Result.CreateSuccess());
```

### Reusable Validation Components

```c#
public static class UserValidationRules
{
    public static ValidationPipeline<User> CreateBasicValidation()
    {
        return new ValidationPipeline<User>()
            .AddRule(ValidateUsername)
            .AddRule(ValidateEmail)
            .AddRule(ValidateAge);
    }

    public static ValidationPipeline<User> CreateExtendedValidation()
    {
        return CreateBasicValidation()
            .AddRule(ValidatePhoneNumber)
            .AddRule(ValidateAddress)
            .AddRule(ValidatePreferences);
    }
}
```

### Async Validation Rules

`ValidationPipeline<T>` supports both sync and async rules natively. Use `AddRule` with a `Func<T, Task<Result>>` for async rules, and `ValidateAsync()` to execute them:

```c#
var pipeline = new ValidationPipeline<User>()
    .AddRule(user => ValidateUsername(user))          // sync rule
    .AddRule(async user =>                            // async rule
    {
        var exists = await userRepository.ExistsAsync(user.Email);
        return exists
            ? Result.Error(EmailTakenKey, user.Email)
            : Result.Ok();
    });

var result = await pipeline.ValidateAsync(user);
```

To stop a rule when the caller cancels (a disconnected HTTP client, a shutdown), add it as `Func<T, CancellationToken, Task<Result>>` and pass the token to `ValidateAsync`. Every token-aware rule receives that token:

```c#
var pipeline = new ValidationPipeline<User>()
    .AddRule(async (user, ct) =>
    {
        var exists = await userRepository.ExistsAsync(user.Email, ct);
        return exists ? Result.Error(EmailTakenKey, user.Email) : Result.Ok();
    });

var result = await pipeline.ValidateAsync(user, cancellationToken);
```

`AbstractValidator<T>` has the same overload on `MustAsync`:

```c#
RuleFor(x => x.Email).MustAsync(async (email, ct) => !await userRepository.ExistsAsync(email, ct));
```

The pipeline checks the token before each async rule, or once before the batch when `ShortCircuit` is false. A cancelled token makes `ValidateAsync` throw `OperationCanceledException` (a rule cancelled mid-run usually throws its subclass `TaskCanceledException`). Token-less rules (`async user => ...`) keep working and ignore the token; omitting the token passes `CancellationToken.None`.

> **Note**: Calling `Validate()` (synchronous) throws `InvalidOperationException` if any async rules have been added. Use `ValidateAsync()` when async rules are present.

> **Implementing `IValidator` yourself**: as of 11.1.0 the interface has an abstract `ValidateObjectAsync(object instance, CancellationToken cancellationToken)`. Implement it and pass the token to your async work. `ValidateObjectAsync(object instance)` is now a default interface method that calls it with `CancellationToken.None`, so you can delete your token-less implementation.

> **Note**: `MustAsync(null)` no longer compiles; it is ambiguous between the token-less and the token-aware overload.

### Short-Circuit Mode

By default, the pipeline collects all validation errors. Set `ShortCircuit = true` to stop on the first failure:

```c#
var pipeline = new ValidationPipeline<User> { ShortCircuit = true }
    .AddRule(user => ValidateBasicInfo(user))
    .AddRule(user => ValidateExpensiveCheck(user));  // skipped if first rule fails

// Works with both Validate() and ValidateAsync()
var result = pipeline.Validate(user);
```

## Best Practices

### 1. Organize Validation Logic

Group related validation rules together and use descriptive names:

```c#
public static class UserValidators
{
    public static Result ValidateIdentity(User user) { /* ... */ }
    public static Result ValidateContact(User user) { /* ... */ }
    public static Result ValidatePermissions(User user) { /* ... */ }
}
```

### 2. Define Validation Keys Consistently

Use a consistent naming convention for validation keys:

```c#
// Domain.Entity.Property.ValidationRule
private static readonly ValidationKeyDefinition UsernameRequiredKey =
    ValidationKeyDefinition.Create("user.username.required");

private static readonly ValidationKeyDefinition EmailFormatKey =
    ValidationKeyDefinition.Create("user.email.format");
```

### 3. Fail Fast vs. Collect All

The pipeline collects all validation messages by default. To stop on the first failure, use the `ShortCircuit` property:

```c#
// Pipeline-level short-circuit
var pipeline = new ValidationPipeline<User> { ShortCircuit = true }
    .AddRule(user => ValidateBasicInfo(user))
    .AddRule(user => PerformExpensiveChecks(user));  // skipped if basic fails
```

For individual rule-level short-circuiting within a single rule function:

```c#
private static Result ExpensiveValidation(User user)
{
    var basicResult = ValidateBasicInfo(user);
    if (basicResult.IsFailure)
        return basicResult;

    return PerformExpensiveChecks(user);
}
```

## Integration Examples

### ASP.NET Core Integration

```c#
[HttpPost]
public IActionResult CreateUser([FromBody] CreateUserRequest request)
{
    var user = mapper.Map<User>(request);
    var validationResult = userValidationPipeline.Validate(user);
    
    if (validationResult.IsFailure)
    {
        return BadRequest(validationResult.ValidationMessages);
    }
    
    var createdUser = userService.Create(validationResult.Value);
    return Ok(createdUser);
}
```

With `JV.ResultUtilities.AspNetCore`, an `AbstractValidator<T>` runs before the endpoint instead, and a
failure answers with an RFC 9457 problem body. Controllers get it from `AddResultValidation()` or
`AddResultValidator<T>()`, which install an MVC filter. Minimal API endpoints opt in with
`.WithResultValidation()`, and a failed pipeline result becomes the same body through
`ToProblemResult()`:

```c#
builder.Services.AddResultProblemDetails();
builder.Services.AddResultValidator<CreateUserRequestValidator>();

app.MapPost("/users", (CreateUserRequest request) =>
    {
        var validationResult = userValidationPipeline.Validate(mapper.Map<User>(request));
        if (validationResult.IsFailure)
            return validationResult.ToProblemResult();

        return Results.Ok(userService.Create(validationResult.Value));
    })
    .WithResultValidation();
```


