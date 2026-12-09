# Result-Types

## Overview

The Result types in this project provide a robust, type-safe error handling system that replaces traditional
exception-based error handling with a more functional approach. The system is designed around the concept that
operations can either succeed or fail, with failures being represented as validation messages rather than exceptions.

## Core Concepts

### Binary Result State

Results are binary - they are either:

- **Successful**: Contain no validation messages
- **Unsuccessful**: Contain one or more validation messages

### Type Safety

The system uses `ValidationKeyDefinition` to ensure type-safe validation messages, requiring users to provide the
correct number and types of parameters when creating validation messages.

### Parameter Passing

`ValidationKeyDefinition` supports multiple ways to provide parameters:
- **Positional**: Using `object[]` or direct values (if count matches).
- **Named (Anonymous Objects)**: `new { name = "John", age = 30 }`.
- **Named (Dictionary)**: `new Dictionary<string, object> { ["name"] = "John" }`.
- **Single Value**: Passing a single value directly if the definition has only one required parameter.
- **Default Values**: Parameters can have default values, making them optional when using named parameters.

See [Validation System](Validation-System.md#type-safe-parameter-validation) for more details.

## Result Type

### `Result` (Non-Generic)

A basic result type that indicates success or failure without carrying a value.

**Properties:**

- `IsSuccessful`: Boolean indicating if the operation succeeded
- `IsFailure`: Boolean indicating if the operation failed
- `ValidationMessages`: Collection of validation messages (empty for successful results)
- `Keys`: The translation keys of `ValidationMessages`, in order, as an `IReadOnlyList<string>` (empty for successful results)

**Usage:**

```c# 
// For operations that don't return a value 
public Result ValidateInput(string input) { 
    if (string.IsNullOrEmpty(input)) 
    {
        return Result.Error(ErrorKey, input);
    }
    
    return Result.Ok();
}
``` 

### `Result<T>` (Generic)

A generic result type that carries a value when successful.

**Properties:**

- `IsSuccessful`: Boolean indicating if the operation succeeded
- `IsFailure`: Boolean indicating if the operation failed
- `ValidationMessages`: Collection of validation messages
- `Keys`: The translation keys of `ValidationMessages`, in order, as an `IReadOnlyList<string>` (empty for successful results)
- `Value`: The actual value (throws `InvalidOperationException` if the result is a failure — use `Match`, `Map`, `Bind`, or check `IsSuccessful` first). JSON serialization does not throw; see [Serializing a result](#serializing-a-result)

**Usage:**

```c# 
// For operations that return a value 
public Result<User> CreateUser(string username, string email) { 
    var validationMessages = new List<ValidationMessage>();  
    // Validation logic...
    
    if (validationMessages.Any())
    {
        return Result.Error(validationMessages);
    }
    
    var user = new User 
    {
        Username = username, 
        Email = email
    };
    return Result.Ok(user);
}

``` 

### Serializing a result

`System.Text.Json` serializes every result, failed or not, with reflection and with a source-generated
`JsonSerializerContext` alike. A failed `Result<T>` writes `Value` as the default of `T` (`null` for a reference
type, `0` for an `int`), followed by the same members a failed `Result` writes:

```c#
var key = ValidationKeyDefinition.Create("User.NotFound");

JsonSerializer.Serialize(Result.Ok(42));
// {"Value":42,"IsSuccessful":true,"IsFailure":false,"ValidationMessages":[],"Keys":[]}

JsonSerializer.Serialize(Result.Error<int>(key));
// {"Value":0,"IsSuccessful":false,"IsFailure":true,"ValidationMessages":[{"TranslationKey":"User.NotFound",...}],"Keys":["User.NotFound"]}
```

- Read `IsSuccessful` before `Value`: a failed `Result<int>` carries `"Value":0`, which is not a real value.
- The serializer reads the value without calling `Value`, so the property keeps throwing on a failed result in code.
  The naming policy applies as usual: under ASP.NET Core's web defaults the member is `value`.
- A minimal API or MVC action can return a failed `Result<T>` as a plain JSON body (`TypedResults.Ok(result)`). For
  an HTTP failure status, return `result.ToProblemResult()` from `JV.ResultUtilities.AspNetCore` instead.
- Results serialize one way only. `JsonSerializer.Deserialize<Result<T>>` throws `NotSupportedException`: the
  result types have no public constructor. Deserialize into your own DTO with the same members.

Each validation message writes `TranslationKey`, `Parameters`, `KeyDefinition`, `RawParameters`, `NamedParameters`
and `Field`. A parameter the key marks with `WithSensitiveParameter` or `WithSensitiveParameters()` is written as
`"***"` wherever its value would appear, so a cache, a message bus or a structured logger that serializes a result
never stores it:

```c#
var key = ValidationKeyDefinition.Create("Feed.Unreachable")
    .WithStringParameter("url")
    .WithIntParameter("attempts")
    .WithSensitiveParameter("url");

JsonSerializer.Serialize(Result.Error(key, new object?[] { "https://admin:s3cr3t@x", 3 }));
// ..."Parameters":["***","3"],"KeyDefinition":{...},"RawParameters":["***",3],"NamedParameters":{"url":"***","attempts":3},"Field":null}...
```

- The message's properties keep the real values in code, so a translator still receives them.
- `Field` is `"***"` when it comes from a sensitive field parameter. A field from `AtField` or `FieldName` is written as given.
- For a key that marks a parameter sensitive, `RawParameters` holds the resolved values by position, even when you
  passed an object or a dictionary. A key that marks nothing writes `RawParameters` as you passed them.
- `RedactedParameters`, `RedactedNamedParameters` and `RedactedField` are not serialized: their values are what
  `Parameters`, `NamedParameters` and `Field` write.

## Validation Messages

### ValidationKeyDefinition

Used to define type-safe validation message keys with strongly-typed parameters.

**Example:**

```c# 
private static readonly ValidationKeyDefinition UsernameInvalidKey = ValidationKeyDefinition
        .Create("user.username.invalid") 
        .WithStringParameter("username")
        .WithIntParameter("minLength");

// Usage 
var message = ValidationMessage.Create(UsernameInvalidKey, "jo", 3);
``` 

### ValidationMessage Types

- **Error**: Critical validation failures
- **Warning**: Non-critical issues
- **Info**: Informational messages

## Result Creation Patterns

### Success Results

```c# 
// Non-generic success 
var result = Result.CreateSuccess();

// Generic success with value 
var result = Result.Create(user);

// Success with informational messages 
var result = Result.Create(user, infoMessages);
``` 

### Failure Results

```c# 
// Single validation message 
var result = Result.Create(ValidationMessage.CreateError(key, parameters));

// Multiple validation messages 
var result = Result.Create(validationMessages);
``` 

## Extension Methods

The system provides several extension methods for working with results:

### Result Extensions

- `Map<TResult>()`: Transform successful results
- `MapAsync<TResult>()`: Asynchronous transformation
- `Bind<TResult>()`: Chain operations that return results
- `Match<TResult>()`: Pattern matching for success/failure
- `Ensure()`: Validate a condition on the value, returning an error if the predicate fails
- `Do()` / `DoAsync()`: Execute side-effects on successful results

> **Note**: `Filter()` is deprecated — use `Ensure()` instead.

### Task Extensions

- `BindSync<TResult>()`: Bind a `Task<Result<T>>` to a synchronous function
- `MapSync<TResult>()`: Map a `Task<Result<T>>` using a synchronous mapper
- `Do()`: Execute a synchronous side-effect on a `Task<Result<T>>`
- `DoAsync()`: Execute an async side-effect on a `Task<Result<T>>`

### Collection Extensions

- `MergeResults()`: Combine multiple results (supports both `IEnumerable<Result>` and `IEnumerable<Result<T>>`)
- `TraverseAll()`: Transform a collection, failing if any item fails (collects all errors)
- `TraverseAllAsync()`: Async sequential version of `TraverseAll`
- `TraverseAllParallelAsync()`: Async parallel version of `TraverseAll`
- `TraversePartialWithErrors()`: Transform a collection, returning successful values and collecting errors separately
- `TraversePartialWithErrorsAsync()`: Async sequential version
- `TraversePartialWithErrorsParallelAsync()`: Async parallel version

### Type Casting

- `Cast<TResult>()`: Re-type a failed `Result<T>` to `Result<TResult>`, forwarding all validation messages. Throws `InvalidOperationException` on successful results — use `Map` instead.

### Key Matching

- `HasError(key)` / `HasError("Entity.Error")`: failed and carries that key
- `HasErrorWithPrefix("Entity.")`: failed and any key starts with the prefix
- `MessagesFor(key)`: the messages carrying that key

### Creating Typed Error Results

`Result.Error<T>()` provides convenient overloads for creating failed `Result<T>` values:

```c#
var key = ValidationKeyDefinition.Create("user.not.found")
    .WithStringParameter("userId");

// No parameters
var result = Result.Error<User>(key);

// Single parameter
var result = Result.Error<User>(key, "user-123");

// Multiple parameters
var result = Result.Error<User>(key, new object[] { "user-123" });
```

### Throwing a Failure

- `ThrowIfFailure()`: throws `ResultException` when the result failed; does nothing on success
- `ToException()`: the `ResultException` for a failed result, for `throw failure.ToException();` as the last statement of a method. Throws `InvalidOperationException` on successful results.
- `Throw()`: throws that `ResultException`; marked `[DoesNotReturn]`, so nullable analysis treats the code after it as unreachable. Throws `InvalidOperationException` on successful results.
- `ThrowIfFailure(extensions)`: as `ThrowIfFailure()`, with `ResultException.Extensions` taken from an anonymous object (`new { readiness }`) or an `IReadOnlyDictionary<string, object?>`; the ASP.NET Core handler copies them into the problem body
- `ResultException.WithExtension(name, value)` / `WithExtensions(dictionary)`: a new exception with the same messages plus those extensions, for `throw failure.ToException().WithExtension("readiness", report);`. `ResultException.ReservedExtensionNames` lists the names an extension cannot take.

See [Exception Bridging](Features-Guide.md#exception-bridging) for when to use which.

### Union View

- `AsUnion()`: views a `Result<T>` as `ResultUnion<T>`, a C# 15 union of `T` or `ResultFailure`, for an exhaustive `switch` expression. A missing arm is `CS8509`; you need no discard arm.
- `ResultFailure`: the failure case. `Messages` is the result's message list, `Keys` its translation keys, `HasError(key)` matches like `result.HasError(key)`.

```c#
string text = userResult.AsUnion() switch
{
    User user => user.Name,
    ResultFailure f => f.Keys[0],
};
```

A successful result holding `null` matches the `null` arm, which the compiler asks for when `T` may be null (`CS8655`), and for a generic `T`. The view is a struct that does not box, so matching a `Result<int>` allocates nothing. `Result<T>` itself is unchanged; it may become the union in a later major version. See [Switching with AsUnion](Features-Guide.md#switching-with-asunion).

## Practical Usage Examples

### Service Layer Validation

```c# 
public class UserService {
    private static readonly ValidationKeyDefinition EmailInvalidKey = 
        ValidationKeyDefinition
            .Create("user.email.invalid")
            .WithStringParameter("email");
    
    public Result<User> ValidateUser(User user)
    {
        var validationMessages = new List<ValidationMessage>();
    
        if (!IsValidEmail(user.Email))
        {
            validationMessages.Add(ValidationMessage.Create(EmailInvalidKey, user.Email));
        }
    
        return validationMessages.Any() 
            ? Result.Create<User>(validationMessages)
            : Result.Create(user);
    }
}
``` 

### Method Chaining

```c# 
var result = ValidateUser(user) 
    .Map(u => EnrichUser(u)) 
    .Bind(u => SaveUser(u)) 
    .Map(u => CreateUserDto(u));
``` 

### Handling Multiple Operations

```c# 
var results = new[] { result1, result2, result3 }
    .MergeResults(); 

if (results.IsSuccessful) { 
    // All operations succeeded 
    var allValues = results.Value; 
}
``` 

## Best Practices

### 1. Use Strongly-Typed Validation Keys

Always define validation keys with proper parameter types to ensure type safety:

```c# 
// Good 
private static readonly ValidationKeyDefinition AgeInvalidKey = ValidationKeyDefinition
    .Create("user.age.invalid") 
    .WithIntParameter("age") 
    .WithIntParameter("minAge");

// Usage 
ValidationMessage.Create(AgeInvalidKey, user.Age, 18);
``` 

### 2. Collect All Validation Messages

Don't fail fast - collect all validation issues to provide comprehensive feedback:

```c# 
public Result ValidateUser(User user) { 
    var messages = new List<ValidationMessage>();  
    
    // Validate all fields
    if (string.IsNullOrEmpty(user.Username))
        messages.Add(ValidationMessage.Create(UsernameRequiredKey));
    
    if (string.IsNullOrEmpty(user.Email))
        messages.Add(ValidationMessage.Create(EmailRequiredKey));
    
    if (user.Age < 18)
        messages.Add(ValidationMessage.Create(AgeInvalidKey, user.Age, 18));
    
    return messages.Any()
        ? Result.Create<User>(messages)
        : Result.Create(user);
}
``` 

### 3. Use Extension Methods for Composition

Leverage the provided extension methods for clean, functional-style composition:

```c# 
return ValidateUser(userData) 
    .Map(user => user with { Id = Guid.NewGuid() }) 
    .Bind(user => repository.SaveAsync(user)) 
    .Map(user => mapper.ToDto(user));
``` 

### 4. Handle Both Success and Failure Cases

Always handle both successful and failed results appropriately:

```c# 
var result = userService.CreateUser(request); 
return result.Match( 
    onSuccess: user => Ok(user), 
    onFailure: messages => BadRequest(messages) 
);
```

This Result type system provides a robust foundation for error handling that promotes clean, maintainable code while
ensuring comprehensive error reporting and type safety.