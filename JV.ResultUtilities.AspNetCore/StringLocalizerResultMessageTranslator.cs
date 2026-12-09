using System.Globalization;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;

namespace JV.ResultUtilities.AspNetCore;

// Inside JV.ResultUtilities.* the bare name resolves to the ValidationMessage *namespace*; an alias
// declared inside this namespace takes precedence and restores the type.
using ValidationMessage = JV.ResultUtilities.ValidationMessage.ValidationMessage;

/// <summary>
/// Translates through <see cref="IStringLocalizer{T}"/>, so <c>.resx</c> files next to
/// <typeparamref name="TResource"/> hold the texts: one entry per
/// <see cref="ValidationMessage.TranslationKey"/>, with <c>{0}</c>, <c>{1}</c>… for the parameters in declaration
/// order. Register it with <c>services.AddLocalization()</c> and
/// <c>services.AddResultProblemDetails&lt;StringLocalizerResultMessageTranslator&lt;TResource&gt;&gt;()</c>.
/// <para>
/// The lookup uses the current UI culture and its parents, then
/// <see cref="StringLocalizerResultMessageTranslatorOptions.DefaultCulture"/>, then falls back to the
/// translation key. The placeholders are filled with the invariant <see cref="ValidationMessage.Parameters"/>, or
/// with the raw values in the current culture when
/// <see cref="StringLocalizerResultMessageTranslatorOptions.FormatParametersInCurrentCulture"/> is set. A message
/// without parameters returns the resource text as written. A text with a placeholder beyond the message's
/// parameters throws <see cref="FormatException"/>, as <see cref="string.Format(IFormatProvider, string, object[])"/>
/// does.
/// </para>
/// <para>
/// A sensitive parameter (<c>WithSensitiveParameter</c>) fills its placeholder with the real value, as every
/// translator receives it: the text shows a value only where its template asks for it. The redacted collections
/// still hide it in exception text, logs and the <c>validation</c> extension.
/// </para>
/// </summary>
/// <typeparam name="TResource">
/// The marker type that names the resources, as for <see cref="IStringLocalizer{T}"/>.
/// </typeparam>
public sealed class StringLocalizerResultMessageTranslator<TResource> : ITryResultMessageTranslator
{
    private readonly IStringLocalizer<TResource> _localizer;
    private readonly StringLocalizerResultMessageTranslatorOptions _options;

    public StringLocalizerResultMessageTranslator(
        IStringLocalizer<TResource> localizer,
        IOptions<StringLocalizerResultMessageTranslatorOptions> options)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(options);
        _localizer = localizer;
        _options = options.Value;
    }

    /// <summary>The translated text, or the translation key when no culture has a resource for it.</summary>
    public string Translate(ValidationMessage message)
    {
        TryTranslate(message, out var text);
        return text;
    }

    /// <inheritdoc />
    public bool TryTranslate(ValidationMessage message, out string text)
    {
        ArgumentNullException.ThrowIfNull(message);

        var template = FindTemplate(message.TranslationKey);
        if (template is null)
        {
            text = message.TranslationKey;
            return false;
        }

        var formatted = Format(template, message);
        text = _options.PostFormat?.Invoke(message, formatted) ?? formatted;
        return true;
    }

    private string? FindTemplate(string key)
    {
        var found = _localizer[key];
        if (!found.ResourceNotFound)
            return found.Value;

        var fallback = _options.DefaultCulture;
        if (fallback is null || fallback.Equals(CultureInfo.CurrentUICulture))
            return null;

        return FindTemplateIn(fallback, key);
    }

    // IStringLocalizer reads the UI culture from the thread; there is no per-call culture argument.
    private string? FindTemplateIn(CultureInfo culture, string key)
    {
        var current = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = culture;
            var found = _localizer[key];
            return found.ResourceNotFound ? null : found.Value;
        }
        finally
        {
            CultureInfo.CurrentUICulture = current;
        }
    }

    private string Format(string template, ValidationMessage message)
    {
        if (message.Parameters.Length == 0)
            return template;

        return string.Format(CultureInfo.CurrentCulture, template, Arguments(message));
    }

    private object?[] Arguments(ValidationMessage message)
    {
        if (!_options.FormatParametersInCurrentCulture)
            return message.Parameters;

        var arguments = new object?[message.Parameters.Length];
        for (var i = 0; i < arguments.Length; i++)
            arguments[i] = RawValue(message, i);

        return arguments;
    }

    /// <summary>
    /// The raw value behind <c>Parameters[index]</c>, read from <see cref="ValidationMessage.NamedParameters"/> by
    /// the declared parameter's name. A lenient message's surplus value has no declared name and keeps its text.
    /// </summary>
    private static object? RawValue(ValidationMessage message, int index)
    {
        var declared = message.KeyDefinition.Parameters;
        if (index < declared.Count && message.NamedParameters.TryGetValue(declared[index].Name, out var value) && value is not null)
            return value;

        return message.Parameters[index];
    }
}
