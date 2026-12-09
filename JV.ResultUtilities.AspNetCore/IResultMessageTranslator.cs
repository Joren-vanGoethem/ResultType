using JV.ResultUtilities.ValidationMessage;

namespace JV.ResultUtilities.AspNetCore;

// Inside JV.ResultUtilities.* the bare name resolves to the ValidationMessage *namespace*; an alias
// declared inside this namespace takes precedence and restores the type.
using ValidationMessage = JV.ResultUtilities.ValidationMessage.ValidationMessage;

/// <summary>
/// Turns a <see cref="ValidationMessage"/> into the human-readable text the client receives.
/// For <c>.resx</c> files, register <see cref="StringLocalizerResultMessageTranslator{TResource}"/>; for any
/// other source (a database, a remote service), your own, with
/// <see cref="ResultServiceCollectionExtensions.AddResultProblemDetails{TTranslator}"/>. Without one the
/// handler falls back to <see cref="KeyResultMessageTranslator"/>. To translate outside the handler, use
/// <see cref="ResultMessageTranslatorExtensions"/>.
/// </summary>
public interface IResultMessageTranslator
{
    string Translate(ValidationMessage message);
}

/// <summary>
/// Default translator: returns the translation key itself. Never produces an empty string, so a
/// missing translation degrades to a stable identifier a developer can search for.
/// </summary>
public sealed class KeyResultMessageTranslator : ITryResultMessageTranslator
{
    public string Translate(ValidationMessage message) => message.TranslationKey;

    /// <summary>Always false: this translator has no translations, only keys.</summary>
    public bool TryTranslate(ValidationMessage message, out string text)
    {
        text = Translate(message);
        return false;
    }
}
