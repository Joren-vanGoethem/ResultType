using System.Reflection;
using JV.ResultUtilities.Testing;
using JV.ResultUtilities.Validation;
using JV.ResultUtilities.ValidationMessage;

namespace ResultTests.Testing;

/// <summary>Keys declared every way the catalog must find: field, property, public, private, nested twice.</summary>
public static class CatalogFixtureKeys
{
    public static readonly ValidationKeyDefinition PublicField = ValidationKeyDefinition.Create("Catalog.PublicField");

    private static readonly ValidationKeyDefinition PrivateField = ValidationKeyDefinition.Create("Catalog.PrivateField");

    public static ValidationKeyDefinition AutoProperty { get; } = ValidationKeyDefinition.Create("Catalog.AutoProperty");

    internal static ValidationKeyDefinition ComputedProperty => ValidationKeyDefinition.Create("Catalog.ComputedProperty");

    // Read only by the catalog; referenced here so the compiler does not report it unused.
    internal static string PrivateFieldKey => PrivateField.Key;

    public static class Orders
    {
        private static class Lines
        {
            internal static readonly ValidationKeyDefinition Nested = ValidationKeyDefinition.Create("Catalog.Orders.Lines.Nested");
        }
    }
}

/// <summary>A static initializer that throws: the catalog reports it and keeps scanning.</summary>
internal static class ThrowingInitializerKeys
{
    internal static readonly ValidationKeyDefinition Broken = Fail();

    private static ValidationKeyDefinition Fail() => throw new InvalidOperationException("initializer failed");
}

/// <summary>A static getter that throws.</summary>
internal static class ThrowingGetterKeys
{
    internal static ValidationKeyDefinition Broken => throw new InvalidOperationException("getter failed");
}

/// <summary>An open generic type's statics exist only per constructed type, so the catalog skips it.</summary>
internal static class GenericKeys<T>
{
    internal static readonly ValidationKeyDefinition Key = ValidationKeyDefinition.Create("Catalog.Generic." + typeof(T).Name);
}

/// <summary>
/// Pins <see cref="ValidationKeyCatalog"/> (issue #48): it finds every key in an assembly and the assemblies it
/// references without configuration, and reports what it could not read instead of failing.
/// </summary>
public class ValidationKeyCatalogTests
{
    private static readonly Assembly ThisAssembly = typeof(ValidationKeyCatalogTests).Assembly;

    [Theory]
    [InlineData("Catalog.PublicField")]
    [InlineData("Catalog.PrivateField")]
    [InlineData("Catalog.AutoProperty")]
    [InlineData("Catalog.ComputedProperty")]
    [InlineData("Catalog.Orders.Lines.Nested")]
    public void FromAssemblyClosure_FindsFieldsAndPropertiesOfAnyVisibilityInNestedTypes(string key)
    {
        var catalog = ValidationKeyCatalog.FromAssemblyClosure(ThisAssembly);

        Assert.True(catalog.Contains(key), $"'{key}' missing from: {string.Join(", ", catalog.Keys.Select(k => k.Key))}");
    }

    [Fact]
    public void FromAssemblyClosure_FollowsReferencedAssemblies()
    {
        var catalog = ValidationKeyCatalog.FromAssemblyClosure(ThisAssembly);

        Assert.Contains(BuiltInValidationKeys.NotNull, catalog.Keys);
        Assert.Contains(typeof(BuiltInValidationKeys).Assembly, catalog.Assemblies);
    }

    [Fact]
    public void FromAssemblyClosure_ScansOnlyAssembliesThatCanDeclareKeys()
    {
        var scanned = ValidationKeyCatalog.FromAssemblyClosure(ThisAssembly).Assemblies.Select(a => a.GetName().Name).ToList();

        Assert.Equal(["JV.ResultUtilities", "JV.ResultUtilities.Testing", "ResultTests"], scanned.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void FromAssemblyClosure_ListsAnAutoPropertyOnce()
    {
        var catalog = ValidationKeyCatalog.FromAssemblyClosure(ThisAssembly);

        Assert.Single(catalog.Keys, k => k.Key == "Catalog.AutoProperty");
    }

    [Fact]
    public void FromAssemblyClosure_SkipsOpenGenericTypes()
    {
        var catalog = ValidationKeyCatalog.FromAssemblyClosure(ThisAssembly);

        Assert.DoesNotContain(catalog.Keys, k => k.Key.StartsWith("Catalog.Generic.", StringComparison.Ordinal));
    }

    [Fact]
    public void FromAssemblyClosure_ReportsThrowingMembers_AndKeepsTheRest()
    {
        var catalog = ValidationKeyCatalog.FromAssemblyClosure(ThisAssembly);

        Assert.Contains(new CatalogLoadFailure("ResultTests.Testing.ThrowingInitializerKeys.Broken", "initializer failed"), catalog.Failures);
        Assert.Contains(new CatalogLoadFailure("ResultTests.Testing.ThrowingGetterKeys.Broken", "getter failed"), catalog.Failures);
        Assert.True(catalog.Contains("Catalog.PublicField"));
    }

    [Fact]
    public void FromAssemblyClosure_RecordsAReferenceThatFailsToLoad_AndKeepsWalking()
    {
        var catalog = ValidationKeyCatalog.FromAssemblyClosure(ThisAssembly, name =>
            name.Name == "JV.ResultUtilities.Testing"
                ? throw new FileNotFoundException($"Could not load '{name.Name}'.")
                : Assembly.Load(name));

        var failure = Assert.Single(catalog.Failures, f => f.Source.StartsWith("JV.ResultUtilities.Testing,", StringComparison.Ordinal));
        Assert.Equal("Could not load 'JV.ResultUtilities.Testing'.", failure.Reason);
        Assert.Contains(BuiltInValidationKeys.NotNull, catalog.Keys);
        Assert.True(catalog.Contains("Catalog.PublicField"));
    }

    [Fact]
    public void From_KeepsEachInstanceOnce_OrderedByKey()
    {
        var b = ValidationKeyDefinition.Create("B");
        var a = ValidationKeyDefinition.Create("A");

        var catalog = ValidationKeyCatalog.From([b, a, b]);

        Assert.Equal([a, b], catalog.Keys);
        Assert.Empty(catalog.Assemblies);
    }

    [Fact]
    public void Where_FiltersTheKeys()
    {
        var catalog = ValidationKeyCatalog.FromAssemblyClosure(ThisAssembly)
            .Where(k => k.Key.StartsWith("Validation.", StringComparison.Ordinal));

        Assert.All(catalog.Keys, k => Assert.StartsWith("Validation.", k.Key));
        Assert.Contains(BuiltInValidationKeys.MaxLength, catalog.Keys);
    }
}
