using System.Globalization;
using JV.ResultUtilities.ValidationMessage;

namespace JV.ResultUtilities.Testing;

/// <summary>
/// Checks that translations cover a <see cref="ValidationKeyCatalog"/>: every key has a resource in every culture,
/// no resource is left over, and each resource's <c>{n}</c> placeholders match the key's parameter count, so a
/// missing parameter fails a test instead of showing up at runtime.
/// </summary>
public static class TranslationCoverage
{
    /// <summary>
    /// Verifies <paramref name="source"/> against <paramref name="catalog"/> for each of <paramref name="cultures"/>.
    /// Resources are looked up by <see cref="ValidationKeyDefinition.TranslationKey"/> with the fallback
    /// <see cref="System.Resources.ResourceManager"/> applies: <c>nl-BE</c>, then <c>nl</c>, then the neutral
    /// resources. A placeholder check passes when the resource uses exactly <c>{0}</c> to <c>{count - 1}</c>.
    /// <para>
    /// These are the lookup and formatting rules of the ASP.NET Core package's
    /// <c>StringLocalizerResultMessageTranslator&lt;TResource&gt;</c>, with one deliberate difference: that
    /// translator's <c>DefaultCulture</c> fills a culture's gap with another language, and coverage still reports
    /// the gap, because the reader would see the wrong language. Like that translator, coverage treats the text of
    /// a key without parameters as plain text: it is shown as written, so only a <c>{n}</c> placeholder in it is
    /// reported, not a stray brace.
    /// </para>
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="cultures"/> is empty.</exception>
    public static TranslationCoverageReport Verify(ValidationKeyCatalog catalog, ITranslationSource source, IEnumerable<CultureInfo> cultures)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(cultures);
        var requested = cultures.Distinct().ToList();
        if (requested.Count == 0)
            throw new ArgumentException("Pass at least one culture to verify.", nameof(cultures));

        var keys = catalog.Keys.GroupBy(k => k.TranslationKey).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        var chains = requested.ToDictionary(c => c, FallbackChain);
        var visited = chains.Values.SelectMany(chain => chain).Distinct().ToList();
        var entries = visited.ToDictionary(c => c, source.GetEntries);

        var issues = MissingTranslations(keys.Keys, requested, chains, entries)
            .Concat(ExtraResources(keys, visited, entries))
            .Concat(PlaceholderIssues(keys, visited, entries))
            .OrderBy(i => i.Kind)
            .ThenBy(i => i.TranslationKey, StringComparer.Ordinal)
            .ThenBy(i => i.Culture?.Name, StringComparer.Ordinal)
            .ToList();
        return new TranslationCoverageReport(keys.Count, requested, issues);
    }

    /// <summary><paramref name="culture"/>, its parents, and the invariant culture last.</summary>
    private static List<CultureInfo> FallbackChain(CultureInfo culture)
    {
        var chain = new List<CultureInfo> { culture };
        while (chain[^1].Name.Length > 0)
            chain.Add(chain[^1].Parent);

        return chain;
    }

    private static IEnumerable<TranslationIssue> MissingTranslations(
        IEnumerable<string> translationKeys,
        List<CultureInfo> requested,
        Dictionary<CultureInfo, List<CultureInfo>> chains,
        Dictionary<CultureInfo, IReadOnlyDictionary<string, string>> entries)
    {
        foreach (var key in translationKeys)
        {
            var lacking = requested.Where(c => !chains[c].Any(v => entries[v].ContainsKey(key))).ToList();
            if (lacking.Count == requested.Count)
            {
                yield return new TranslationIssue(TranslationIssueKind.MissingKey, key, null, "no culture translates this key.");
                continue;
            }

            var present = string.Join(", ", requested.Except(lacking).Select(TranslationIssue.CultureLabel));
            foreach (var culture in lacking)
                yield return new TranslationIssue(TranslationIssueKind.CultureGap, key, culture, $"translated in {present}, but not here.");
        }
    }

    private static IEnumerable<TranslationIssue> ExtraResources(
        Dictionary<string, List<ValidationKeyDefinition>> keys,
        List<CultureInfo> visited,
        Dictionary<CultureInfo, IReadOnlyDictionary<string, string>> entries) =>
        from culture in visited
        from name in entries[culture].Keys
        where !keys.ContainsKey(name)
        select new TranslationIssue(TranslationIssueKind.ExtraResource, name, culture, "no key in the catalog uses this resource.");

    private static IEnumerable<TranslationIssue> PlaceholderIssues(
        Dictionary<string, List<ValidationKeyDefinition>> keys,
        List<CultureInfo> visited,
        Dictionary<CultureInfo, IReadOnlyDictionary<string, string>> entries) =>
        from culture in visited
        from entry in entries[culture]
        where keys.ContainsKey(entry.Key)
        from issue in CheckPlaceholders(entry.Key, entry.Value, culture, keys[entry.Key])
        select issue;

    /// <summary>One issue per key definition sharing this translation key whose parameter count the text does not fit.</summary>
    private static IEnumerable<TranslationIssue> CheckPlaceholders(
        string translationKey, string text, CultureInfo culture, List<ValidationKeyDefinition> definitions)
    {
        var indices = FormatPlaceholders.PlaceholderIndices(text);
        if (indices == null)
            return InvalidFormat(translationKey, text, culture, definitions);

        return definitions
            .Where(d => !FitsParameterCount(indices, d.Parameters.Count))
            .DistinctBy(d => (d.Key, d.Parameters.Count))
            .Select(d => new TranslationIssue(TranslationIssueKind.PlaceholderMismatch, translationKey, culture, MismatchDetail(text, indices, d)));
    }

    /// <summary>
    /// An unparseable text breaks only a key with parameters: <c>string.Format</c> throws on it. The text of a key
    /// without parameters is shown as written, so a brace in it is not an error.
    /// </summary>
    private static IEnumerable<TranslationIssue> InvalidFormat(
        string translationKey, string text, CultureInfo culture, List<ValidationKeyDefinition> definitions)
    {
        if (definitions.All(d => d.Parameters.Count == 0))
            return [];

        return [new TranslationIssue(TranslationIssueKind.InvalidFormat, translationKey, culture, $"\"{text}\" has an unmatched brace or a placeholder without an index.")];
    }

    /// <summary>True when the indices are exactly 0 to <paramref name="count"/> - 1.</summary>
    private static bool FitsParameterCount(SortedSet<int> indices, int count) =>
        indices.Count == count && (count == 0 || indices.Max == count - 1);

    private static string MismatchDetail(string text, SortedSet<int> indices, ValidationKeyDefinition key)
    {
        var uses = indices.Count == 0 ? "no placeholder" : string.Join(", ", indices.Select(i => $"{{{i}}}"));
        var count = key.Parameters.Count;
        var declares = count == 0
            ? "no parameters, so it needs no placeholder"
            : $"{count} parameter(s) ({string.Join(", ", key.Parameters.Select(p => p.Name))}), so it needs {Needed(count)}";
        return $"\"{text}\" uses {uses}; key {key.Key} declares {declares}.";
    }

    private static string Needed(int count) => count == 1 ? "{0}" : $"{{0}} to {{{count - 1}}}";
}
