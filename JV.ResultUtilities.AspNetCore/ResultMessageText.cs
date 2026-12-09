namespace JV.ResultUtilities.AspNetCore;

// Inside JV.ResultUtilities.* the bare name resolves to the ValidationMessage *namespace*; an alias
// declared inside this namespace takes precedence and restores the type.
using ValidationMessage = JV.ResultUtilities.ValidationMessage.ValidationMessage;

/// <summary>
/// The text forms of a <see cref="ValidationMessage"/> that the problem body, the hub filter and
/// <see cref="KeyWithParametersResultMessageTranslator"/> share, so they render a message the same way.
/// </summary>
internal static class ResultMessageText
{
    /// <summary>The translated text, or the translation key when the translator returns nothing.</summary>
    public static string TranslateOrKey(IResultMessageTranslator translator, ValidationMessage message)
    {
        var text = translator.Translate(message);
        return string.IsNullOrEmpty(text) ? message.TranslationKey : text;
    }

    /// <summary>
    /// <c>Key (p1, p2)</c> with the invariant-formatted parameters, or the key alone when there are none.
    /// Sensitive values show as <see cref="JV.ResultUtilities.ValidationMessage.ValidationParameter.RedactedValue"/>
    /// (<see cref="ValidationMessage.RedactedParameters"/>).
    /// </summary>
    public static string KeyWithParameters(ValidationMessage message)
    {
        if (message.RedactedParameters.Count == 0)
            return message.TranslationKey;

        return $"{message.TranslationKey} ({string.Join(", ", message.RedactedParameters)})";
    }
}
