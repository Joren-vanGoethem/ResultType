using System.Globalization;
using System.Xml.Linq;

namespace JV.ResultUtilities.Testing;

/// <summary>
/// Reads translations from <c>.resx</c> files named the way <see cref="System.Resources.ResourceManager"/> finds
/// them: <c>{baseName}.resx</c> for the neutral resources and <c>{baseName}.{culture}.resx</c> per culture, for
/// example <c>Translations.en.resx</c> and <c>Translations.nl-BE.resx</c>. Parses the XML directly, so it needs
/// neither the ResX designer nor System.Windows.Forms.
/// </summary>
public sealed class ResxTranslationSource : ITranslationSource
{
    private readonly string _directory;
    private readonly string _baseName;
    private readonly Dictionary<string, IReadOnlyDictionary<string, string>> _byCulture = new(StringComparer.OrdinalIgnoreCase);

    private ResxTranslationSource(string directory, string baseName)
    {
        _directory = directory;
        _baseName = baseName;
    }

    /// <summary>
    /// A source over the <paramref name="baseName"/> files in <paramref name="directory"/>. A relative directory is
    /// resolved against the current directory, which for <c>dotnet test</c> is the test project's output folder.
    /// </summary>
    /// <exception cref="DirectoryNotFoundException">
    /// <paramref name="directory"/> does not exist; without this a mistyped path would report every key as missing.
    /// </exception>
    public static ResxTranslationSource FromDirectory(string directory, string baseName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentException.ThrowIfNullOrWhiteSpace(baseName);
        var fullPath = Path.GetFullPath(directory);
        if (!Directory.Exists(fullPath))
            throw new DirectoryNotFoundException($"The translations directory '{fullPath}' does not exist.");

        return new ResxTranslationSource(fullPath, baseName);
    }

    /// <summary>
    /// The entries of <c>{baseName}.{culture}.resx</c>, or of <c>{baseName}.resx</c> for the invariant culture; empty
    /// when that file does not exist. Each file is read once.
    /// </summary>
    public IReadOnlyDictionary<string, string> GetEntries(CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        if (_byCulture.TryGetValue(culture.Name, out var cached))
            return cached;

        var path = Path.Combine(_directory, FileName(culture));
        var entries = File.Exists(path) ? ReadFile(path) : new Dictionary<string, string>();
        _byCulture[culture.Name] = entries;
        return entries;
    }

    /// <summary>
    /// The string resources of one <c>.resx</c> file, by name. A <c>data</c> element with a <c>type</c> other than
    /// <see cref="string"/>, or with a <c>mimetype</c>, holds a file, image or serialized object and is skipped.
    /// </summary>
    public static IReadOnlyDictionary<string, string> ReadFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var root = XDocument.Load(path).Root;
        var entries = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var data in root?.Elements("data").Where(IsStringResource) ?? [])
            entries[data.Attribute("name")!.Value] = data.Element("value")?.Value ?? string.Empty;

        return entries;
    }

    private string FileName(CultureInfo culture) =>
        culture.Name.Length == 0 ? $"{_baseName}.resx" : $"{_baseName}.{culture.Name}.resx";

    private static bool IsStringResource(XElement data)
    {
        var type = data.Attribute("type")?.Value;
        return !string.IsNullOrWhiteSpace(data.Attribute("name")?.Value) &&
               data.Attribute("mimetype") == null &&
               (type == null || type.StartsWith("System.String", StringComparison.Ordinal));
    }
}
