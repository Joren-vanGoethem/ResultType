# JV.ResultUtilities.Testing

Test helpers for [JV.ResultUtilities](https://www.nuget.org/packages/JV.ResultUtilities). The package has
three parts:

- **`ResultAssert`** asserts on a `Result`. When an assertion fails, the message lists the keys and parameters the result carried.
- **`ValidationKeyCatalog`** finds every `ValidationKeyDefinition` in your app and the assemblies it references. You keep no list of key classes or assembly prefixes.
- **`TranslationCoverage`** checks your `.resx` translations against that catalog. It reports missing keys, per-culture gaps, leftover resources and `{n}` placeholders that do not match a key's parameter count.

The package depends on no test framework. A failed assertion throws `ResultAssertionException`, which
xUnit, NUnit and MSTest all report as a failed test.

```bash
dotnet add package JV.ResultUtilities.Testing
```

## Assertions

```csharp
using JV.ResultUtilities.Testing;

ResultAssert.Succeeded(result);                                    // Result or Result<T>
var user = ResultAssert.Succeeded(service.GetUser(id));            // returns the value of a Result<T>
var message = ResultAssert.HasError(result, ValidationKeys.User.NameTooLong);   // returns the message
Assert.Equal(50, message.NamedParameters["MaxLength"]);
ResultAssert.FailedWithExactly(result, ValidationKeys.User.NameTooLong, ValidationKeys.User.EmailInvalid);
```

`Assert.True(result.HasError(key))` fails with `Expected: True, Actual: False`. `ResultAssert.HasError` says
what the result carried:

```text
Expected a failed result with key 'User.EmailInvalid', but it failed with 1 message:
  - User.NameTooLong (Name: "a-very-long-name", MaxLength: 10)
```

- Keys compare on `ValidationKeyDefinition.Key`, the same way `result.HasError(key)` compares them.
- `FailedWithExactly` ignores order but counts repeats. A key listed once matches one message. The failure message names the `missing` and the `unexpected` keys.
- When a key's translation key differs from the key, the message shows it as `[translation key ...]`.
- When the message names a field, the message shows it as `[field ...]`.
- Parameter values and the field come from `RedactedNamedParameters` and `RedactedField`. A parameter the key marks with `WithSensitiveParameter` prints as `"***"`, so a secret never reaches test output or a CI log. The message `HasError` returns still holds the real values.

## Finding every key

```csharp
var catalog = ValidationKeyCatalog.FromAssemblyClosure(typeof(ValidationKeys).Assembly);
```

`FromAssemblyClosure` scans the root assembly and every assembly it references, directly or through other
references. It reads static fields and static properties of type `ValidationKeyDefinition`, public or not,
in nested types too. It needs no configuration:

- It does not follow assemblies signed with a Microsoft key (the runtime, ASP.NET Core and `Microsoft.Extensions.*`). It decides from the reference alone, so it never loads them.
- It scans only JV.ResultUtilities and the assemblies that reference it. No other assembly can declare a key.
- A reference that fails to load does not stop the walk, and neither does a type that fails to load or a static initializer or getter that throws. Each one lands in `catalog.Failures`. Read it when a key you expected is missing.
- Reading a static member runs its type's static initializer.

Pass your application's assembly, not the test assembly. A test assembly's own keys would land in the
catalog. Use `catalog.Where(k => ...)` to filter keys out, or `ValidationKeyCatalog.From(keys)` to list
them by hand.

## Translation coverage

```csharp
[Fact]
public void TranslationsCoverEveryValidationKey()
{
    var catalog = ValidationKeyCatalog.FromAssemblyClosure(typeof(ValidationKeys).Assembly);
    var resources = ResxTranslationSource.FromDirectory("../../../../MyApi/Translations", "Translations");

    TranslationCoverage.Verify(catalog, resources, [new CultureInfo("en"), new CultureInfo("nl")])
        .ThrowIfIncomplete();
}
```

When a Dutch resource drops a parameter, the test fails with:

```text
Translation coverage of 9 key(s) in en, nl: 1 issue(s).
Placeholders do not match the key's parameters:
  - [nl] User.NameTooLong: "naam {0} is te lang" uses {0}; key User.NameTooLong declares 2 parameter(s) (Name, MaxLength), so it needs {0} to {1}.
```

- Resources are looked up by each key's `TranslationKey`. The lookup falls back the way `ResourceManager` does: `nl-BE`, then `nl`, then the neutral `Translations.resx`.
- These are the lookup and formatting rules of `StringLocalizerResultMessageTranslator<TResource>` in JV.ResultUtilities.AspNetCore, with one difference. That translator's `DefaultCulture` fills a culture's gap with another language. Coverage still reports the gap, because the reader would see the wrong language.
- The report has five kinds of `TranslationIssue`:
  - `MissingKey`: no culture translates the key.
  - `CultureGap`: one culture lacks a key that another culture translates.
  - `ExtraResource`: no key uses the resource.
  - `PlaceholderMismatch`: the placeholders are not exactly `{0}` to `{count - 1}`.
  - `InvalidFormat`: `string.Format` would throw on the text. This applies only to a key with parameters. Like the shipped translator, coverage shows the text of a key without parameters as written, so a stray brace in it is fine and only a `{n}` placeholder is reported.
- Placeholders are counted by index. `{0,-10}`, `{1:N0}` and a repeated `{0}` all count, and an escaped `{{0}}` does not.
- `ResxTranslationSource` reads `{baseName}.resx` and `{baseName}.{culture}.resx` with `System.Xml.Linq`. It needs no ResX designer and no System.Windows.Forms. It skips file, image and serialized-object entries. A directory that does not exist throws `DirectoryNotFoundException` with the full path.
- `Verify` returns a `TranslationCoverageReport`. Call `ThrowIfIncomplete()`, or assert on `report.Issues` with your own framework.
- If your translations live somewhere other than `.resx` files (JSON, a database), implement `ITranslationSource`.

## Trimming and Native AOT

The package is `IsAotCompatible`. `FromAssemblyClosure` reflects over whole assemblies and is marked
`[RequiresUnreferencedCode]`. It is meant for test projects, which are not trimmed. Every other API here
is trim-safe, including `ValidationKeyCatalog.From(keys)`.
