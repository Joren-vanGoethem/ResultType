using JV.ResultUtilities.ValidationMessage;

namespace JV.ResultUtilities.AspNetCore;

// Inside JV.ResultUtilities.* the bare name resolves to the ValidationMessage *namespace*; an alias
// declared inside this namespace takes precedence and restores the type.
using ValidationMessage = JV.ResultUtilities.ValidationMessage.ValidationMessage;

/// <summary>
/// Translation for code outside the exception handler — a health endpoint, a controller that adds a
/// translated hint, a hub — with the handler's rules: the <see cref="ValidationMessage.TranslationKey"/> is
/// translated, and an empty translation falls back to that key. They use the same helper as the problem body's
/// <c>detail</c> and <c>errors</c>, so the text is the same. The translator receives the real parameter values,
/// sensitive ones included, as it does in the handler. Extension methods, so an existing
/// <see cref="IResultMessageTranslator"/> implementation gains them without a change.
/// </summary>
public static class ResultMessageTranslatorExtensions
{
    extension(IResultMessageTranslator translator)
    {
        /// <summary>
        /// Returns true and the translated text when a translation exists for <paramref name="message"/>;
        /// false when none does, with <paramref name="text"/> set to the text the handler would show instead
        /// (the translation key, or the translator's own fallback). A translator that implements
        /// <see cref="ITryResultMessageTranslator"/> answers itself. For any other translator, a translation that
        /// is empty or equal to the translation key counts as missing.
        /// </summary>
        public bool TryTranslate(ValidationMessage message, out string text)
        {
            ArgumentNullException.ThrowIfNull(translator);
            ArgumentNullException.ThrowIfNull(message);

            if (translator is ITryResultMessageTranslator lookup)
                return lookup.TryTranslate(message, out text);

            text = ResultMessageText.TranslateOrKey(translator, message);
            return !string.Equals(text, message.TranslationKey, StringComparison.Ordinal);
        }

        /// <summary>
        /// Translates <paramref name="key"/> with positional <paramref name="parameters"/>, one per declared
        /// parameter, the same as <c>Translate(ValidationMessage.Create(key, parameters))</c>. Falls back to the
        /// translation key. Throws <see cref="ArgumentException"/> when the parameters do not match the key,
        /// as <see cref="ValidationMessage.Create(ValidationKeyDefinition, object?[])"/> does.
        /// </summary>
        public string Translate(ValidationKeyDefinition key, params object?[] parameters)
        {
            ArgumentNullException.ThrowIfNull(translator);
            ArgumentNullException.ThrowIfNull(key);

            return ResultMessageText.TranslateOrKey(translator, ValidationMessage.Create(key, parameters));
        }

        /// <summary>
        /// The translated messages of <paramref name="failure"/> joined with <paramref name="separator"/>:
        /// the <c>detail</c> the exception handler writes for the same failure, when
        /// <paramref name="separator"/> is <see cref="ResultProblemDetailsOptions.MessageSeparator"/> (default
        /// "; "). Empty for a successful result.
        /// </summary>
        public string Describe(ResultType failure, string separator = "; ")
        {
            ArgumentNullException.ThrowIfNull(translator);
            ArgumentNullException.ThrowIfNull(failure);
            ArgumentNullException.ThrowIfNull(separator);

            return string.Join(separator, failure.ValidationMessages.Select(m => ResultMessageText.TranslateOrKey(translator, m)));
        }
    }
}
