using JV.ResultUtilities.ValidationMessage;

namespace JV.ResultUtilities.AspNetCore;

/// <summary>
/// How <see cref="ResultProblemDetailsOptions.FieldFormat"/> renders a message's field (its
/// <c>ValidationMessage.RedactedField</c>) in the <c>errors</c> keys and <c>validation[].field</c> of a problem body.
/// <see cref="ResultProblemDetailsOptions.UnnamedFieldKey"/>, used for a message without a field, is never converted.
/// </summary>
public enum ResultFieldFormat
{
    /// <summary>
    /// The field exactly as the message carries it, e.g. <c>tags[2]</c>, <c>email</c>, or <c>/steps/3/target</c>
    /// when that is what the code gave. The 11.0.0 behaviour.
    /// </summary>
    Name,

    /// <summary>
    /// An RFC 6901 JSON pointer through <see cref="FieldPath.ToJsonPointer"/>: <c>tags[2]</c> → <c>/tags/2</c>,
    /// <c>references[0].url</c> → <c>/references/0/url</c>, <c>email</c> → <c>/email</c>. A field that already
    /// starts with <c>/</c> is kept as it is.
    /// </summary>
    JsonPointer,
}
