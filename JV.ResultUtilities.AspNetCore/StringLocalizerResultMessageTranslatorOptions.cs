using System.Globalization;

namespace JV.ResultUtilities.AspNetCore;

// Inside JV.ResultUtilities.* the bare name resolves to the ValidationMessage *namespace*; an alias
// declared inside this namespace takes precedence and restores the type.
using ValidationMessage = JV.ResultUtilities.ValidationMessage.ValidationMessage;

/// <summary>
/// Configures <see cref="StringLocalizerResultMessageTranslator{TResource}"/>. Set it with
/// <c>services.Configure&lt;StringLocalizerResultMessageTranslatorOptions&gt;(…)</c>. The defaults look up the
/// request's UI culture only, fill the placeholders with the invariant <see cref="ValidationMessage.Parameters"/>
/// and run no hook.
/// </summary>
public sealed class StringLocalizerResultMessageTranslatorOptions
{
    /// <summary>
    /// The culture to look in when the current UI culture and its parents have no resource for a key, for
    /// example your <c>RequestLocalizationOptions.DefaultRequestCulture</c>. Needed when your resources have
    /// culture-specific files only (<c>Messages.en.resx</c>, <c>Messages.nl.resx</c>) and no neutral
    /// <c>Messages.resx</c>. Default null: no fallback culture, a missing resource falls back to the key.
    /// </summary>
    public CultureInfo? DefaultCulture { get; set; }

    /// <summary>
    /// Fill the <c>{0}</c>… placeholders with the raw parameter values formatted with
    /// <see cref="CultureInfo.CurrentCulture"/> (<c>1,5</c> for a Dutch reader) instead of the invariant
    /// <see cref="ValidationMessage.Parameters"/> (<c>1.5</c>). Request localization sets the current culture per
    /// request. Default false.
    /// </summary>
    public bool FormatParametersInCurrentCulture { get; set; }

    /// <summary>
    /// Runs on every translation found, after the parameters are filled in, and returns the text to use: for
    /// example to HTML-encode it or add a support reference. It does not run when no resource exists and the
    /// key is returned. Default null.
    /// </summary>
    public Func<ValidationMessage, string, string>? PostFormat { get; set; }
}
