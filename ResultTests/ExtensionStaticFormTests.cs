using System.Net;
using System.Reflection;
using System.Runtime.CompilerServices;
using JV.ResultUtilities;
using JV.ResultUtilities.Exceptions;
using JV.ResultUtilities.Extensions;
using JV.ResultUtilities.ValidationMessage;

namespace ResultTests;

/// <summary>
/// Pins source compatibility of the extension classes after their move to extension blocks (issue #21):
/// each member stays callable as a static method on its class, with the receiver as first argument and
/// the same parameter names, through method groups, and through reflection.
/// </summary>
public class ExtensionStaticFormTests
{
    private static readonly ValidationKeyDefinition NotFound =
        ValidationKeyDefinition.Create("Item.NotFound").WithHttpStatusCode(HttpStatusCode.NotFound);

    // Every public static class in the library that declares extension members, so a new one is checked too.
    private static readonly Type[] ExtensionClasses = typeof(Result).Assembly.GetExportedTypes()
        .Where(t => t is { IsAbstract: true, IsSealed: true } && t.IsDefined(typeof(ExtensionAttribute), false))
        .ToArray();

    [Fact]
    public void ExtensionClasses_AreDiscovered()
    {
        Assert.Contains(typeof(AsyncResultExtensions), ExtensionClasses);
        Assert.Contains(typeof(ResultCollectionExtensions), ExtensionClasses);
        Assert.Contains(typeof(ResultExtensions), ExtensionClasses);
        Assert.Contains(typeof(ResultTransformationExtensions), ExtensionClasses);
        Assert.Contains(typeof(HttpStatusCodeExtensions), ExtensionClasses);
        Assert.Contains(typeof(TranslationKeyBuilderExtensions), ExtensionClasses);
    }

    [Fact]
    public void ResultExtensions_StaticForm()
    {
        var ok = Result.Ok(5);

        Assert.True(ResultExtensions.Ensure(ok, v => v > 0, NotFound).IsSuccessful);
        Assert.True(ResultExtensions.HasError(Result.Error(NotFound), NotFound));
        Assert.True(ResultExtensions.HasErrorWithPrefix(Result.Error(NotFound), "Item."));
        Assert.Single(ResultExtensions.MessagesFor(Result.Error(NotFound), NotFound));
        Assert.True(ResultExtensions.MergeResults(new[] { Result.Ok(), Result.Error(NotFound) }).IsFailure);
        Assert.True(ResultExtensions.OnSuccess(Result.Ok(), () => Result.Error(NotFound)).IsFailure);
        Assert.Throws<ResultException>(() => ResultExtensions.ThrowIfFailure(Result.Error<int>(NotFound)));
        Assert.Equal(["Item.NotFound"], ResultExtensions.ToException(failure: Result.Error(NotFound)).Keys);
        Assert.Throws<ResultException>(() => ResultExtensions.Throw(failure: Result.Error<int>(NotFound)));

        var seen = 0;
        ResultExtensions.Do(ok, v => seen = v);
        Assert.Equal(5, seen);
    }

    [Fact]
    public async Task ResultExtensions_StaticForm_Async()
    {
        var seen = 0;
        var result = await ResultExtensions.DoAsync(Task.FromResult(Result.Ok(3)), v =>
        {
            seen = v;
            return Task.CompletedTask;
        });

        Assert.Equal(3, seen);
        Assert.True(result.IsSuccessful);
        Assert.True((await ResultExtensions.MergeResults(new[] { Task.FromResult(Result.Ok(1)) })).IsSuccessful);
    }

    [Fact]
    public async Task AsyncResultExtensions_StaticForm()
    {
        var mapped = await AsyncResultExtensions.MapAsync(Result.Ok(2), v => Task.FromResult(v * 10));
        var bound = await AsyncResultExtensions.BindSync(Task.FromResult(Result.Ok(2)), v => Result.Ok(v + 1));
        var matched = await AsyncResultExtensions.MatchAsync(
            Task.FromResult(Result.Error(NotFound)),
            () => Task.FromResult("ok"),
            _ => Task.FromResult("failed"));
        var tokenAware = await AsyncResultExtensions.MapAsync(
            Task.FromResult(Result.Ok(1)), (v, _) => Task.FromResult(v + 1), CancellationToken.None);

        Assert.Equal(20, mapped.Value);
        Assert.Equal(3, bound.Value);
        Assert.Equal("failed", matched);
        Assert.Equal(2, tokenAware.Value);
    }

    [Fact]
    public async Task ResultCollectionExtensions_StaticForm()
    {
        var all = ResultCollectionExtensions.TraverseAll(new[] { 1, 2 }, v => Result.Ok(v * 2));
        var sequential = await ResultCollectionExtensions.TraverseAllAsync(
            new[] { 1, 2 }, (v, _) => Task.FromResult(Result.Ok(v)), CancellationToken.None);
        var (results, errors) = ResultCollectionExtensions.TraversePartialWithErrors(
            new[] { 1, 2 }, v => v == 1 ? Result.Ok(v) : Result.Error<int>(NotFound));

        Assert.Equal([2, 4], all.Value);
        Assert.Equal([1, 2], sequential.Value);
        Assert.Equal([1], results.Value);
        Assert.Single(errors);
    }

    [Fact]
    public void ResultTransformationExtensions_StaticForm_WithNamedArguments()
    {
        var mapped = ResultTransformationExtensions.Map(result: Result.Ok(2), mapper: v => v + 1);
        var bound = ResultTransformationExtensions.Bind(result: Result.Ok(2), binder: v => Result.Ok(v * 3));
        var matched = ResultTransformationExtensions.Match(
            result: Result.Ok(), onSuccess: () => "ok", onFailure: _ => "failed");

        Assert.Equal(3, mapped.Value);
        Assert.Equal(6, bound.Value);
        Assert.Equal("ok", matched);
    }

    [Fact]
    public void HttpStatusCodeAndTranslationKeyBuilderExtensions_StaticForm()
    {
        var key = TranslationKeyBuilderExtensions.WithIntParameter(
            definition: ValidationKeyDefinition.Create("Item.TooMany"), name: "max", defaultValue: 3);
        var annotated = HttpStatusCodeExtensions.WithHttpStatusCode(key, HttpStatusCode.Conflict);

        Assert.Single(key.Parameters);
        Assert.Equal(HttpStatusCode.Conflict, HttpStatusCodeExtensions.GetHttpStatusCode(annotated));
        Assert.Equal(HttpStatusCode.NotFound, HttpStatusCodeExtensions.GetHttpStatusCode(Result.Error(NotFound)));
        Assert.True(HttpStatusCodeExtensions.TryGetHttpStatusCode(
            Result.Error(NotFound).ValidationMessages[0], out var code));
        Assert.Equal(HttpStatusCode.NotFound, code);
    }

    [Fact]
    public void MethodGroups_ConvertInStaticAndExtensionForm()
    {
        Func<Result<int>, Func<int, string>, Result<string>> staticGroup = ResultTransformationExtensions.Map;
        Func<Func<int, string>, Result<string>> boundGroup = Result.Ok(7).Map;
        Func<ResultType, string, bool> hasError = ResultExtensions.HasError;

        Assert.Equal("7", staticGroup(Result.Ok(7), v => v.ToString()).Value);
        Assert.Equal("7", boundGroup(v => v.ToString()).Value);
        Assert.True(hasError(Result.Error(NotFound), "Item.NotFound"));
    }

    [Fact]
    public void Reflection_FindsAndInvokesTheStaticMethods()
    {
        var hasError = typeof(ResultExtensions).GetMethod(
            nameof(ResultExtensions.HasError), [typeof(ResultType), typeof(string)])!;

        Assert.True(hasError.IsDefined(typeof(ExtensionAttribute)));
        Assert.Equal(true, hasError.Invoke(null, [Result.Error(NotFound), "Item.NotFound"]));
    }

    [Fact]
    public void EveryPublicMethodIsAnExtensionMethod()
    {
        var notExtensions = ExtensionClasses
            .SelectMany(c => c.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(m => !m.IsDefined(typeof(ExtensionAttribute)))
            .Select(m => $"{m.DeclaringType!.Name}.{m.Name}");

        Assert.Empty(notExtensions);
    }

    /// <summary>
    /// None of these methods constrains a type parameter, so in metadata every type parameter must read as
    /// unconstrained (nullable byte 2), as the source declares. An extension block can emit a bogus
    /// <c>notnull</c> (1) or an oblivious (0) byte on the static implementation method (dotnet/roslyn#79896),
    /// which makes <c>ResultExtensions.Ensure(nullableResult, ...)</c> warn CS8714 for consumers. The members
    /// that hit it stay classic extension methods; this test catches the next one.
    /// </summary>
    [Fact]
    public void TypeParametersKeepTheirUnconstrainedNullability()
    {
        var wrong = ExtensionClasses
            .SelectMany(c => c.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .SelectMany(m => m.GetGenericArguments().Select(t => (Method: m, Parameter: t)))
            .Where(x => EffectiveNullableByte(x.Parameter, x.Method) != 2)
            .Select(x => $"{x.Method.DeclaringType!.Name}.{x.Method}: {x.Parameter.Name} reads " +
                         EffectiveNullableByte(x.Parameter, x.Method));

        Assert.Empty(wrong);
    }

    private static byte EffectiveNullableByte(Type typeParameter, MethodInfo method) =>
        NullableByte(typeParameter.GetCustomAttributesData(), "NullableAttribute")
        ?? NullableByte(method.GetCustomAttributesData(), "NullableContextAttribute")
        ?? NullableByte(method.DeclaringType!.GetCustomAttributesData(), "NullableContextAttribute")
        ?? 0;

    private static byte? NullableByte(IEnumerable<CustomAttributeData> attributes, string name) =>
        attributes.FirstOrDefault(a => a.AttributeType.Name == name)?.ConstructorArguments[0].Value as byte?;
}
