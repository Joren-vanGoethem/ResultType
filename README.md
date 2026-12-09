# JV.ResultUtilities

## Packages

| Package | Purpose |
|---|---|
| `JV.ResultUtilities` | The Result type, validation keys and messages, validation pipeline and `AbstractValidator<T>` |
| `JV.ResultUtilities.AspNetCore` | `ResultException` → RFC 9457 ProblemDetails handler with per-key HTTP status, structured errors, a `.resx` translator and translation helpers, and request validation filter |
| `JV.ResultUtilities.AspNetCore.OpenApi` | `AddResultProblemDetailsOpenApi()`: documents 4xx/5xx responses of a `Microsoft.AspNetCore.OpenApi` document as `ResultProblemDetails` |
| `JV.ResultUtilities.Testing` | Framework-neutral test helpers: `ResultAssert` with failure messages that name the keys a result carried, `ValidationKeyCatalog` to find every key in an assembly and its references, and `TranslationCoverage` to check `.resx` files for missing keys and `{n}` placeholder counts |

## Requirements

From version 11.1.0, the packages target `net11.0` only. If your app still runs on .NET 10, stay on 11.0.x. Your own code needs no particular C# version. Building this repository needs the .NET 11 SDK, 11.0.100 or later; `global.json` sets that minimum and rolls forward to newer SDKs.

From version 11.1.0, the packages are trim- and Native AOT-compatible (`IsAotCompatible`). `ValidationMessage.Create`, `Result.Error` and `Result<T>.Error` calls that pass an anonymous object, a dictionary, an `object[]` or a single value work in a trimmed or AOT app with no warnings. `Result.Error<T>(key, value)` does warn, even for a single value, because it takes the value as `object`; write `Result<T>.Error(key, value)` instead. Every call that still needs reflection over a runtime type is marked `[RequiresUnreferencedCode]`, so the compiler warns at the call site and the warning names the trim-safe alternative. A parameters value typed as a base class or interface is now read through that type's properties; the guide lists the three affected call shapes. See [Trimming and Native AOT](Features-Guide.md#trimming-and-native-aot). `JV.ResultUtilities.Testing` sets `IsAotCompatible` too. Its one reflection API, `ValidationKeyCatalog.FromAssemblyClosure`, is marked `[RequiresUnreferencedCode]` and is meant for test projects, which are not trimmed.

## Overview

This package provides a robust Result type implementation for handling success and failure states in your application.
It includes type-safe validation messages using `ValidationKeyDefinition` to ensure that users provide the correct
number and types of parameters when creating validation messages.

Results are binary - they are either successful (contain no validation messages) or unsuccessful (contain one or more
validation messages).

## Table of Contents

- [Result Types](Result-Types.md)
  - [Core Concepts](Result-Types.md#core-concepts)
  - [Binary Result State](Result-Types.md#binary-result-state)
  - [Type Safety](Result-Types.md#type-safety)
  - [Result Types](Result-Types.md#result-type)
  - [Result Creation Patterns](Result-Types.md#result-creation-patterns)
  - [Extensions Methods](Result-Types.md#extension-methods)
  - [Usage Examples](Result-Types.md#practical-usage-examples)
  - [Best Practices](Result-Types.md#best-practices)
- [Validation System](Validation-System.md)
  - [Core Components](Validation-System.md#core-components)
  - [Basic Usage](Validation-System.md#basic-usage)
  - [Validation Rules](Validation-System.md#validation-rules)
  - [Translation Key Definition](Validation-System.md#translation-key-definitions)
  - [Validation Message Types](Validation-System.md#validation-message-types)
  - [Advanced Pipeline Patterns](Validation-System.md#advanced-pipeline-patterns)
  - [Integration Examples](Validation-System.md#integration-examples)
- [Features Guide](Features-Guide.md) - All features explained with real-world examples and when-to-use guidance
  - [Result Creation](Features-Guide.md#result-creation)
  - [Accessing Values Safely](Features-Guide.md#accessing-values-safely) (IsSuccessful, Match, [AsUnion switch](Features-Guide.md#switching-with-asunion))
  - [Functional Combinators](Features-Guide.md#functional-combinators) (Map, Bind, Match, Ensure, Do)
  - [Merging Results](Features-Guide.md#merging-results)
  - [Collection Operations](Features-Guide.md#collection-operations) (TraverseAll, TraversePartialWithErrors)
  - [Validation Messages](Features-Guide.md#validation-messages) (Keys, Parameters, FieldName, Metadata, HttpStatusCode, HttpStatusPriority, NamedParameters, Culture, CreateLenient, RawParameters, HasError, sensitive parameters, runtime fields, enum-like parameters)
  - [Validation Pipeline](Features-Guide.md#validation-pipeline) (Sync, Async, ShortCircuit)
  - [Exception Bridging](Features-Guide.md#exception-bridging) (ThrowIfFailure, ToException, Throw, Keys)
  - [ASP.NET Core package](Features-Guide.md#aspnet-core-jvresultutilitiesaspnetcore) — ProblemDetails handler, per-key HTTP status, request validation, OpenAPI problem responses, `.resx` translation
  - [Async Pipelines](Features-Guide.md#async-pipelines)
  - [Testing package](Features-Guide.md#testing-jvresultutilitiestesting) — `ResultAssert`, key catalog, translation coverage
