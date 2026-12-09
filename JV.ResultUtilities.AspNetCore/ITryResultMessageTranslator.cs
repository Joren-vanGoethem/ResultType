namespace JV.ResultUtilities.AspNetCore;

// Inside JV.ResultUtilities.* the bare name resolves to the ValidationMessage *namespace*; an alias
// declared inside this namespace takes precedence and restores the type.
using ValidationMessage = JV.ResultUtilities.ValidationMessage.ValidationMessage;

/// <summary>
/// An <see cref="IResultMessageTranslator"/> that can tell a missing translation apart from a translation.
/// Optional: implement it when your source knows whether a resource exists, and
/// <see cref="ResultMessageTranslatorExtensions.TryTranslate"/> asks it instead of guessing from the text.
/// <see cref="StringLocalizerResultMessageTranslator{TResource}"/>, <see cref="KeyResultMessageTranslator"/> and
/// <see cref="KeyWithParametersResultMessageTranslator"/> implement it.
/// </summary>
public interface ITryResultMessageTranslator : IResultMessageTranslator
{
    /// <summary>
    /// Returns true and the translated text when a translation exists for <paramref name="message"/>.
    /// Returns false when none does, with <paramref name="text"/> set to the fallback the translator answers
    /// with instead: the message's <see cref="ValidationMessage.TranslationKey"/>, or for
    /// <see cref="KeyWithParametersResultMessageTranslator"/> the key with its parameters. Never empty.
    /// </summary>
    bool TryTranslate(ValidationMessage message, out string text);
}
