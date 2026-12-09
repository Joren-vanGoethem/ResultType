using JV.ResultUtilities;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ResultTests;

/// <summary>
/// Pins what the C# 15 compiler says about a switch over <c>result.AsUnion()</c> (issue #56): it is exhaustive
/// without a discard arm, a missing case is CS8509, and a value type that may be null needs a <c>null</c> arm
/// (CS8655). Each snippet is compiled in-test against this build of the library, with the compiler version the
/// SDK ships, so the diagnostics are the ones a caller sees.
/// </summary>
public class ResultUnionCompilerTests
{
    private const string Usings = """
        using JV.ResultUtilities;
        using JV.ResultUtilities.Extensions;
        public sealed record User(string Name);
        public static class Snippet
        {
        """;

    private static readonly MetadataReference[] References =
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator)
        .Append(typeof(Result).Assembly.Location)
        .Distinct()
        .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
        .ToArray();

    /// <summary>The ids of every warning and error the snippet's members produce, sorted.</summary>
    private static string[] DiagnosticIds(string members)
    {
        var tree = CSharpSyntaxTree.ParseText(Usings + members + "\n}",
            new CSharpParseOptions(LanguageVersion.CSharp15));
        var compilation = CSharpCompilation.Create("Snippet", [tree], References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        return compilation.GetDiagnostics()
            .Where(d => d.Severity >= DiagnosticSeverity.Warning)
            .Select(d => d.Id)
            .Order()
            .ToArray();
    }

    [Fact]
    public void ValueAndFailureArms_AreExhaustive_WithoutADiscard()
        => Assert.Empty(DiagnosticIds("""
            static string M(Result<int> r) => r.AsUnion() switch { int i => $"{i}", ResultFailure f => f.Keys[0] };
            static string N(Result<User> r) => r.AsUnion() switch { User u => u.Name, ResultFailure f => f.Keys[0] };
            """));

    [Fact]
    public void MissingFailureArm_IsCS8509()
        => Assert.Equal(["CS8509"], DiagnosticIds("""
            static string M(Result<int> r) => r.AsUnion() switch { int i => $"{i}" };
            """));

    [Fact]
    public void MissingValueArm_IsCS8509()
        => Assert.Equal(["CS8509"], DiagnosticIds("""
            static string M(Result<int> r) => r.AsUnion() switch { ResultFailure f => f.Keys[0] };
            """));

    [Fact]
    public void NullableValue_WithoutANullArm_IsCS8655()
        => Assert.Equal(["CS8655"], DiagnosticIds("""
            static string M(Result<string?> r) => r.AsUnion() switch { string s => s, ResultFailure f => f.Keys[0] };
            """));

    [Fact]
    public void NullableValue_WithANullArm_IsExhaustive()
        => Assert.Empty(DiagnosticIds("""
            static string M(Result<string?> r) => r.AsUnion() switch { string s => s, ResultFailure f => f.Keys[0], null => "" };
            """));

    [Fact]
    public void GenericValue_WithoutANullArm_IsCS8655()
        => Assert.Equal(["CS8655"], DiagnosticIds("""
            static string M<T>(Result<T> r) => r.AsUnion() switch { T v => $"{v}", ResultFailure f => f.Keys[0] };
            """));

    /// <summary>
    /// <see cref="Result{TValue}"/> itself is not a union: the issue's original pattern, without <c>AsUnion()</c>,
    /// still does not compile. Making the result the union is deferred (#57).
    /// </summary>
    [Fact]
    public void SwitchOnTheResultItself_StillDoesNotCompile()
        => Assert.Contains("CS8121", DiagnosticIds("""
            static string M(Result<int> r) => r switch { int i => $"{i}", ResultFailure f => f.Keys[0] };
            """));

    /// <summary>Existing type patterns over the result keep compiling, which making it the union broke (#57).</summary>
    [Fact]
    public void TypePatternsOnTheResult_StillCompile()
        => Assert.Empty(DiagnosticIds("""
            static bool M(object r) => r is Result<int>;
            static bool N(Result<int> r) => r is ResultType;
            static int O(ResultType r) => r switch { Result<int> x => x.ValidationMessages.Count, _ => 0 };
            """));
}
