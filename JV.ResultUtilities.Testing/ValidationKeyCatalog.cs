using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using JV.ResultUtilities.ValidationMessage;

namespace JV.ResultUtilities.Testing;

/// <summary>
/// The <see cref="ValidationKeyDefinition"/>s an application declares, for tests that check every key:
/// <see cref="TranslationCoverage"/> verifies their translations. Build it with
/// <see cref="FromAssemblyClosure(Assembly)"/> to find the keys without a hand-kept list, or with
/// <see cref="From"/> to list them yourself.
/// </summary>
public sealed class ValidationKeyCatalog
{
    internal const string ScanningMessage =
        "Reads static fields and properties of every type in the scanned assemblies with reflection, and trimming can " +
        "remove them. Use this in a test project, which is not trimmed; in a trimmed or Native AOT app, build the " +
        "catalog with ValidationKeyCatalog.From(keys) instead.";

    private ValidationKeyCatalog(
        IReadOnlyList<ValidationKeyDefinition> keys,
        IReadOnlyList<Assembly> assemblies,
        IReadOnlyList<CatalogLoadFailure> failures)
    {
        Keys = keys;
        Assemblies = assemblies;
        Failures = failures;
    }

    /// <summary>
    /// Every key found, each instance once, ordered by <see cref="ValidationKeyDefinition.Key"/>. Two instances
    /// declared for the same key string both appear, so a translation check sees each parameter list.
    /// </summary>
    public IReadOnlyList<ValidationKeyDefinition> Keys { get; }

    /// <summary>The assemblies whose types were scanned; empty for a catalog built with <see cref="From"/>.</summary>
    public IReadOnlyList<Assembly> Assemblies { get; }

    /// <summary>
    /// What could not be read: a referenced assembly that failed to load, a type that failed to load, or a
    /// static member whose initializer threw. Check it when a key you expected is missing from <see cref="Keys"/>.
    /// </summary>
    public IReadOnlyList<CatalogLoadFailure> Failures { get; }

    /// <summary>True when the catalog holds a key with this <see cref="ValidationKeyDefinition.Key"/>.</summary>
    public bool Contains(string key) => Keys.Any(k => k.Key == key);

    /// <summary>A catalog of exactly <paramref name="keys"/>, without reflection. Duplicate instances are kept once.</summary>
    public static ValidationKeyCatalog From(IEnumerable<ValidationKeyDefinition> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        return new ValidationKeyCatalog(Order(keys.Distinct<ValidationKeyDefinition>(ReferenceEqualityComparer.Instance)), [], []);
    }

    /// <summary>
    /// A catalog of the keys accepted by <paramref name="predicate"/>, for example to leave out keys a test
    /// assembly declares for itself.
    /// </summary>
    public ValidationKeyCatalog Where(Func<ValidationKeyDefinition, bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        return new ValidationKeyCatalog(Keys.Where(predicate).ToList(), Assemblies, Failures);
    }

    /// <summary>
    /// Finds every static field and static property of type <see cref="ValidationKeyDefinition"/>, public or not,
    /// in <paramref name="root"/> and in every assembly it references, directly or through other references.
    /// Nested types are included. No prefix list is needed: framework assemblies (signed with a Microsoft
    /// key) are not followed, and only assemblies that reference JV.ResultUtilities are scanned, because only
    /// they can declare a key. A reference that cannot be loaded is recorded in <see cref="Failures"/> and
    /// the walk goes on.
    /// </summary>
    /// <remarks>
    /// Reading a static member runs its type's static initializer. Pass the assembly of your application
    /// (for example <c>typeof(SomeDomainType).Assembly</c>), not the test assembly, or filter test keys out with
    /// <see cref="Where"/>.
    /// </remarks>
    [RequiresUnreferencedCode(ScanningMessage)]
    public static ValidationKeyCatalog FromAssemblyClosure(Assembly root)
    {
        ArgumentNullException.ThrowIfNull(root);
        return FromAssemblyClosure(root, Assembly.Load);
    }

    /// <summary><see cref="FromAssemblyClosure(Assembly)"/> with the loader replaced, for tests of load failures.</summary>
    [RequiresUnreferencedCode(ScanningMessage)]
    internal static ValidationKeyCatalog FromAssemblyClosure(Assembly root, Func<AssemblyName, Assembly> load)
    {
        var failures = new List<CatalogLoadFailure>();
        var assemblies = AssemblyClosure.Walk(root, load, failures)
            .Where(AssemblyClosure.CanDeclareKeys)
            .ToList();
        var keys = assemblies.SelectMany(a => KeyScanner.Scan(a, failures)).Distinct<ValidationKeyDefinition>(ReferenceEqualityComparer.Instance);
        return new ValidationKeyCatalog(Order(keys), assemblies, failures);
    }

    private static List<ValidationKeyDefinition> Order(IEnumerable<ValidationKeyDefinition> keys) =>
        keys.OrderBy(k => k.Key, StringComparer.Ordinal)
            .ThenBy(k => k.TranslationKey, StringComparer.Ordinal)
            .ToList();
}

/// <summary>Something <see cref="ValidationKeyCatalog.FromAssemblyClosure(Assembly)"/> could not read, and why.</summary>
/// <param name="Source">The assembly name, type or member that failed, e.g. <c>MyApp.Keys.Orders.NotFound</c>.</param>
/// <param name="Reason">The exception message.</param>
public sealed record CatalogLoadFailure(string Source, string Reason)
{
    /// <inheritdoc />
    public override string ToString() => $"{Source}: {Reason}";
}
