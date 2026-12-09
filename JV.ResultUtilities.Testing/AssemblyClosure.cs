using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using JV.ResultUtilities.ValidationMessage;

namespace JV.ResultUtilities.Testing;

/// <summary>Walks an assembly's references for <see cref="ValidationKeyCatalog.FromAssemblyClosure(Assembly)"/>.</summary>
internal static class AssemblyClosure
{
    private static readonly string CoreAssemblyName = typeof(ValidationKeyDefinition).Assembly.GetName().Name!;

    /// <summary>
    /// The public key tokens Microsoft signs the runtime, ASP.NET Core and Microsoft.Extensions assemblies with.
    /// Those assemblies never reference application code, so the walk does not follow them; deciding from the
    /// reference's name means they are not even loaded.
    /// </summary>
    private static readonly HashSet<string> FrameworkKeyTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "b77a5c561934e089", // ECMA: mscorlib and the oldest System assemblies
        "b03f5f7f11d50a3a", // Microsoft: most System.* reference assemblies
        "7cec85d7bea7798e", // System.Private.CoreLib
        "cc7b13ffcd2ddd51", // netstandard and System.* facades
        "adb9793829ddae60", // Microsoft.AspNetCore.* and Microsoft.Extensions.*
        "31bf3856ad364e35", // Microsoft shared key
    };

    /// <summary>
    /// <paramref name="root"/> and every non-framework assembly reachable through its references, each once by
    /// simple name, in breadth-first order. A reference that fails to load is added to <paramref name="failures"/>.
    /// </summary>
    [RequiresUnreferencedCode(ValidationKeyCatalog.ScanningMessage)]
    public static List<Assembly> Walk(Assembly root, Func<AssemblyName, Assembly> load, List<CatalogLoadFailure> failures)
    {
        var found = new List<Assembly> { root };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { root.GetName().Name ?? string.Empty };
        for (var i = 0; i < found.Count; i++)
        {
            var next = found[i].GetReferencedAssemblies().Where(r => !IsFramework(r) && seen.Add(r.Name ?? string.Empty));
            found.AddRange(next.Select(r => TryLoad(r, load, failures)).OfType<Assembly>());
        }

        return found;
    }

    /// <summary>True for JV.ResultUtilities itself and for assemblies that reference it: no other assembly can declare a key.</summary>
    [RequiresUnreferencedCode(ValidationKeyCatalog.ScanningMessage)]
    public static bool CanDeclareKeys(Assembly assembly) =>
        assembly.GetName().Name == CoreAssemblyName ||
        assembly.GetReferencedAssemblies().Any(r => r.Name == CoreAssemblyName);

    private static bool IsFramework(AssemblyName reference)
    {
        var token = reference.GetPublicKeyToken();
        return token is { Length: > 0 } && FrameworkKeyTokens.Contains(Convert.ToHexString(token));
    }

    private static Assembly? TryLoad(AssemblyName reference, Func<AssemblyName, Assembly> load, List<CatalogLoadFailure> failures)
    {
        try
        {
            return load(reference);
        }
        catch (Exception e) when (e is IOException or BadImageFormatException)
        {
            // FileNotFoundException and FileLoadException are IOExceptions: a reference the app never deploys.
            failures.Add(new CatalogLoadFailure(reference.FullName, e.Message));
            return null;
        }
    }
}
