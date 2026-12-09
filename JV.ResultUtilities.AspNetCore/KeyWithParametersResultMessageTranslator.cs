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
/// extension; do not put values there that a client must not see.
/// </summary>
public sealed class KeyWithParametersResultMessageTranslator : IResultMessageTranslator
{
    public string Translate(ValidationMessage message) => ResultMessageText.KeyWithParameters(message);
}
