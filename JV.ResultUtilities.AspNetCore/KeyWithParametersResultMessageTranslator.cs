namespace JV.ResultUtilities.AspNetCore;

// Inside JV.ResultUtilities.* the bare name resolves to the ValidationMessage *namespace*; an alias
// declared inside this namespace takes precedence and restores the type.
using ValidationMessage = JV.ResultUtilities.ValidationMessage.ValidationMessage;

/// <summary>
/// Translator for hosts without translations: renders the key with its parameters,
/// <c>User.NotFound (3f2c…)</c>, or the key alone, <c>User.NameRequired</c>, when it has none. Parameters
/// are <see cref="ValidationMessage.Parameters"/>, formatted with the invariant culture. Register it with
/// <c>AddResultProblemDetails&lt;KeyWithParametersResultMessageTranslator&gt;()</c>. Every parameter value
/// reaches the client in <c>detail</c> and <c>errors</c>, as it already does in the <c>validation</c>
/// extension, except a parameter the key marks sensitive: it renders as <c>***</c>, the same as in the
/// <c>validation</c> extension. This translator dumps every parameter without a key author choosing to, so it
/// follows the redaction; a translator with real templates receives the real value and shows it where its
/// template asks for it.
/// </summary>
public sealed class KeyWithParametersResultMessageTranslator : ITryResultMessageTranslator
{
    public string Translate(ValidationMessage message) => ResultMessageText.KeyWithParameters(message);

    /// <summary>Always false: this translator has no translations. <paramref name="text"/> is the key with its parameters.</summary>
    public bool TryTranslate(ValidationMessage message, out string text)
    {
        text = Translate(message);
        return false;
    }
}
