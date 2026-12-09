using System.Globalization;

namespace JV.ResultUtilities.Testing;

/// <summary>
/// The translations <see cref="TranslationCoverage"/> checks. <see cref="ResxTranslationSource"/> reads
/// <c>.resx</c> files; implement this for translations kept anywhere else (JSON, a database).
/// </summary>
public interface ITranslationSource
{
    /// <summary>
    /// The resources declared for exactly <paramref name="culture"/>, by name, without falling back to a parent
    /// culture: <see cref="TranslationCoverage"/> applies the fallback itself. <see cref="CultureInfo.InvariantCulture"/>
    /// asks for the neutral resources. Return an empty dictionary when the culture has none.
    /// </summary>
    IReadOnlyDictionary<string, string> GetEntries(CultureInfo culture);
}
