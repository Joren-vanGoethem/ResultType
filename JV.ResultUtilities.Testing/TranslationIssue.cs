using System.Globalization;

namespace JV.ResultUtilities.Testing;

/// <summary>What <see cref="TranslationCoverage"/> found wrong with one resource.</summary>
public enum TranslationIssueKind
{
    /// <summary>No requested culture translates the key, not even through a parent or the neutral resources.</summary>
    MissingKey,

    /// <summary>Some requested cultures translate the key, but this one does not.</summary>
    CultureGap,

    /// <summary>A resource whose name is the translation key of no key in the catalog: left behind, or mistyped.</summary>
    ExtraResource,

    /// <summary>
    /// The resource's <c>{n}</c> placeholders are not exactly <c>{0}</c> to <c>{count - 1}</c> for the key's
    /// parameter count: a parameter is never shown, or the text asks for one the key does not pass.
    /// </summary>
    PlaceholderMismatch,

    /// <summary>
    /// The resource of a key with parameters is not a valid composite format string, so formatting it throws
    /// <see cref="FormatException"/>. The text of a key without parameters is shown as written and never gets this issue.
    /// </summary>
    InvalidFormat,
}

/// <summary>One finding of <see cref="TranslationCoverage.Verify"/>.</summary>
/// <param name="Kind">What is wrong.</param>
/// <param name="TranslationKey">The resource name, which is the key's <c>TranslationKey</c>.</param>
/// <param name="Culture">The culture whose resources hold the problem; null for <see cref="TranslationIssueKind.MissingKey"/>.</param>
/// <param name="Detail">A sentence that explains the finding, quoting the resource text where it matters.</param>
public sealed record TranslationIssue(TranslationIssueKind Kind, string TranslationKey, CultureInfo? Culture, string Detail)
{
    /// <inheritdoc />
    public override string ToString()
    {
        var culture = Culture == null ? string.Empty : $"[{CultureLabel(Culture)}] ";
        return $"{culture}{TranslationKey}: {Detail}";
    }

    /// <summary>The culture name, or <c>invariant</c> for the neutral resources.</summary>
    internal static string CultureLabel(CultureInfo culture) => culture.Name.Length == 0 ? "invariant" : culture.Name;
}
