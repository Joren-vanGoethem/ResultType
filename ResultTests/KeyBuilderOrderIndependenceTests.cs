using System.Net;
using System.Reflection;
using JV.ResultUtilities.Extensions;
using JV.ResultUtilities.ValidationMessage;

namespace ResultTests;

/// <summary>
/// Pins issue #37: every <c>With…Parameter</c> builder keeps the <see cref="ValidationKeyDefinition.FieldName"/>
/// and <see cref="ValidationKeyDefinition.Metadata"/> of the key it extends, so the order of the <c>With…</c>
/// calls does not change the key. The builders are discovered by reflection, so a builder added later is
/// covered without touching this file.
/// </summary>
public class KeyBuilderOrderIndependenceTests
{
    private static readonly MethodInfo[] ParameterBuilders = typeof(TranslationKeyBuilderExtensions)
        .GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
        .Where(m => !m.IsGenericMethodDefinition // WithEnumParameter<TEnum> takes a type argument; EnumLikeParameterTests covers it
                    && m.Name.StartsWith("With", StringComparison.Ordinal)
                    && m.Name.EndsWith("Parameter", StringComparison.Ordinal)
                    && m.ReturnType == typeof(ValidationKeyDefinition))
        .ToArray();

    private static readonly Dictionary<string, Func<ValidationKeyDefinition, ValidationKeyDefinition>> KeyModifiers = new()
    {
        ["WithFieldName"] = key => key.WithFieldName("email"),
        ["WithMetadata"] = key => key.WithMetadata("severity", "warning"),
        ["WithHttpStatusCode"] = key => key.WithHttpStatusCode(HttpStatusCode.NotFound),
    };

    public static TheoryData<string> Builders => new(ParameterBuilders.Select(m => m.Name));

    public static TheoryData<string, string> BuilderAndModifier
    {
        get
        {
            var data = new TheoryData<string, string>();
            foreach (var builder in ParameterBuilders)
            foreach (var modifier in KeyModifiers.Keys)
                data.Add(builder.Name, modifier);
            return data;
        }
    }

    private static ValidationKeyDefinition Build(ValidationKeyDefinition key, string builder, string parameterName = "value") =>
        (ValidationKeyDefinition)ParameterBuilders.Single(m => m.Name == builder).Invoke(null, [key, parameterName, null])!;

    private static void AssertSameKey(ValidationKeyDefinition expected, ValidationKeyDefinition actual)
    {
        Assert.Equal(expected.Key, actual.Key);
        Assert.Equal(expected.TranslationKey, actual.TranslationKey);
        Assert.Equal(expected.FieldName, actual.FieldName);
        Assert.Equal(expected.Metadata.OrderBy(e => e.Key), actual.Metadata.OrderBy(e => e.Key));
        Assert.Equal(
            expected.Parameters.Select(p => (p.Name, p.Type, p.DefaultValue)),
            actual.Parameters.Select(p => (p.Name, p.Type, p.DefaultValue)));
    }

    [Fact]
    public void Discovery_FindsOneBuilderPerParameterType()
    {
        var bare = ValidationKeyDefinition.Create("Key.Bare");

        var producedTypes = ParameterBuilders.Select(m => Build(bare, m.Name).Parameters.Single().Type);

        Assert.Equal(Enum.GetValues<ParameterType>().Order(), producedTypes.Order());
    }

    [Theory]
    [MemberData(nameof(BuilderAndModifier))]
    public void ModifierBeforeOrAfterBuilder_GivesTheSameKey(string builder, string modifier)
    {
        var apply = KeyModifiers[modifier];
        var bare = ValidationKeyDefinition.Create("Key.Name", "key.translation");

        var modifierFirst = Build(apply(bare), builder);
        var modifierLast = apply(Build(bare, builder));

        Assert.Single(modifierFirst.Parameters);
        Assert.True(modifierFirst.FieldName != null || modifierFirst.Metadata.Count > 0, $"{modifier} was lost by {builder}");
        AssertSameKey(modifierLast, modifierFirst);
    }

    [Theory]
    [MemberData(nameof(Builders))]
    public void Builder_KeepsEverythingSetBeforeIt_AndAppendsAfterExistingParameters(string builder)
    {
        var annotated = ValidationKeyDefinition.Create("Key.Name")
            .WithStringParameter("first")
            .WithFieldName("email")
            .WithMetadata("severity", "warning")
            .WithHttpStatusCode(HttpStatusCode.Conflict);

        var extended = Build(annotated, builder, "second");

        Assert.Equal("email", extended.FieldName);
        Assert.True(extended.TryGetMetadata<string>("severity", out var severity));
        Assert.Equal("warning", severity);
        Assert.True(extended.TryGetHttpStatusCode(out var status));
        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal(new[] { "first", "second" }, extended.Parameters.Select(p => p.Name));
    }

    [Theory]
    [MemberData(nameof(Builders))]
    public void Builder_LeavesTheKeyItExtendsUnchanged(string builder)
    {
        var original = ValidationKeyDefinition.Create("Key.Name").WithFieldName("email");

        _ = Build(original, builder);

        Assert.Empty(original.Parameters);
        Assert.Equal("email", original.FieldName);
    }

    [Fact]
    public void Issue37_StatusBeforeGuidParameter_IsStillReadBack()
    {
        var key = ValidationKeyDefinition.Create("User.NotFound")
            .WithHttpStatusCode(HttpStatusCode.NotFound)
            .WithGuidParameter("id");

        Assert.True(key.TryGetHttpStatusCode(out var status));
        Assert.Equal(HttpStatusCode.NotFound, status);
    }

    [Fact]
    public void Issue37_FieldNameBeforeStringParameter_IsKept()
    {
        var key = ValidationKeyDefinition.Create("User.Email.Invalid")
            .WithFieldName("email")
            .WithStringParameter("value");

        Assert.Equal("email", key.FieldName);
    }
}
