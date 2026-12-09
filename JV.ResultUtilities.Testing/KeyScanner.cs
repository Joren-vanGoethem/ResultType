using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using JV.ResultUtilities.ValidationMessage;

namespace JV.ResultUtilities.Testing;

/// <summary>Reads the <see cref="ValidationKeyDefinition"/> static members of one assembly.</summary>
internal static class KeyScanner
{
    private const BindingFlags StaticMembers =
        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    /// <summary>
    /// Every key held by a static field or a parameterless static property of a type in <paramref name="assembly"/>.
    /// <see cref="Assembly.GetTypes"/> lists nested types too, so no recursion is needed. Open generic types are
    /// skipped: their statics exist only per constructed type.
    /// </summary>
    [RequiresUnreferencedCode(ValidationKeyCatalog.ScanningMessage)]
    public static IEnumerable<ValidationKeyDefinition> Scan(Assembly assembly, List<CatalogLoadFailure> failures)
    {
        var keys = new List<ValidationKeyDefinition>();
        foreach (var type in LoadableTypes(assembly, failures).Where(t => !t.ContainsGenericParameters))
        {
            keys.AddRange(KeyFields(type).Select(f => Read(f, () => f.GetValue(null), failures)).OfType<ValidationKeyDefinition>());
            keys.AddRange(KeyProperties(type).Select(p => Read(p, () => p.GetValue(null), failures)).OfType<ValidationKeyDefinition>());
        }

        return keys;
    }

    [RequiresUnreferencedCode(ValidationKeyCatalog.ScanningMessage)]
    private static IEnumerable<FieldInfo> KeyFields(Type type) =>
        type.GetFields(StaticMembers).Where(f => f.FieldType == typeof(ValidationKeyDefinition));

    [RequiresUnreferencedCode(ValidationKeyCatalog.ScanningMessage)]
    private static IEnumerable<PropertyInfo> KeyProperties(Type type) =>
        type.GetProperties(StaticMembers).Where(p =>
            p.PropertyType == typeof(ValidationKeyDefinition) && p.GetMethod != null && p.GetIndexParameters().Length == 0);

    private static object? Read(MemberInfo member, Func<object?> read, List<CatalogLoadFailure> failures)
    {
        try
        {
            return read();
        }
        catch (Exception e) when (e is TypeInitializationException or TargetInvocationException)
        {
            // A static initializer or getter that throws hides only its own keys; report it and keep scanning.
            failures.Add(new CatalogLoadFailure($"{member.DeclaringType?.FullName}.{member.Name}", RootCause(e).Message));
            return null;
        }
    }

    /// <summary>The exception the initializer or getter threw, under the reflection wrappers around it.</summary>
    private static Exception RootCause(Exception e)
    {
        while (e is TypeInitializationException or TargetInvocationException && e.InnerException != null)
            e = e.InnerException;

        return e;
    }

    [RequiresUnreferencedCode(ValidationKeyCatalog.ScanningMessage)]
    private static IEnumerable<Type> LoadableTypes(Assembly assembly, List<CatalogLoadFailure> failures)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException e)
        {
            failures.AddRange(e.LoaderExceptions.OfType<Exception>()
                .Select(x => new CatalogLoadFailure(assembly.GetName().Name ?? assembly.FullName ?? "?", x.Message)));
            return e.Types.OfType<Type>();
        }
    }
}
