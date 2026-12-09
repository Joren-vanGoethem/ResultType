using System.Globalization;
using System.Text;

namespace JV.ResultUtilities.Testing;

/// <summary>
/// The outcome of <see cref="TranslationCoverage.Verify"/>. Call <see cref="ThrowIfIncomplete"/> in a test, or
/// read <see cref="Issues"/> to assert on them with your own framework.
/// </summary>
public sealed class TranslationCoverageReport
{
    internal TranslationCoverageReport(int keyCount, IReadOnlyList<CultureInfo> cultures, IReadOnlyList<TranslationIssue> issues)
    {
        KeyCount = keyCount;
        Cultures = cultures;
        Issues = issues;
    }

    /// <summary>How many distinct translation keys were checked.</summary>
    public int KeyCount { get; }

    /// <summary>The cultures that were checked, in the order they were passed.</summary>
    public IReadOnlyList<CultureInfo> Cultures { get; }

    /// <summary>Every finding, grouped by <see cref="TranslationIssue.Kind"/>, then ordered by key and culture.</summary>
    public IReadOnlyList<TranslationIssue> Issues { get; }

    /// <summary>True when every key is translated in every culture with matching placeholders, and no resource is left over.</summary>
    public bool IsComplete => Issues.Count == 0;

    /// <summary>Throws when <see cref="IsComplete"/> is false.</summary>
    /// <exception cref="ResultAssertionException">Some issue was found; the message is <see cref="ToString"/>.</exception>
    public void ThrowIfIncomplete()
    {
        if (!IsComplete)
            throw new ResultAssertionException(ToString());
    }

    /// <summary>A summary line, then each issue under a heading for its kind.</summary>
    public override string ToString()
    {
        var cultures = string.Join(", ", Cultures.Select(TranslationIssue.CultureLabel));
        var text = new StringBuilder($"Translation coverage of {KeyCount} key(s) in {cultures}: ");
        if (IsComplete)
            return text.Append("complete.").ToString();

        text.Append($"{Issues.Count} issue(s).");
        foreach (var group in Issues.GroupBy(i => i.Kind))
        {
            text.Append(Environment.NewLine).Append(Heading(group.Key));
            foreach (var issue in group)
                text.Append(Environment.NewLine).Append("  - ").Append(issue);
        }

        return text.ToString();
    }

    private static string Heading(TranslationIssueKind kind) => kind switch
    {
        TranslationIssueKind.MissingKey => "Missing in every culture:",
        TranslationIssueKind.CultureGap => "Missing in a culture:",
        TranslationIssueKind.ExtraResource => "Not used by any key:",
        TranslationIssueKind.PlaceholderMismatch => "Placeholders do not match the key's parameters:",
        TranslationIssueKind.InvalidFormat => "Not a valid format string:",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };
}
