using System.Collections.Generic;
using System.ComponentModel;
using System.Text.Json.Serialization;

namespace JV.ResultUtilities.ValidationMessage
{
    /// <summary>
    /// The base of <see cref="ValidationMessage"/>; it exists for JSON serialization only. System.Text.Json reads
    /// every public getter, and <see cref="ValidationMessage.Parameters"/>, <see cref="ValidationMessage.RawParameters"/>,
    /// <see cref="ValidationMessage.NamedParameters"/> and <see cref="ValidationMessage.Field"/> hold the real value
    /// of a parameter the key marks sensitive. Those properties are <c>[JsonIgnore]</c> and hide the protected ones
    /// declared here, which the serializer reads in their place: with reflection and through a source-generated
    /// <c>JsonSerializerContext</c>, under the same names and naming policy. A serialized message therefore writes
    /// <see cref="ValidationParameter.RedactedValue"/> for every sensitive value, and the same values as the public
    /// properties when the key marks nothing sensitive. Not meant to be derived from or referenced directly.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public abstract class SerializedValidationMessage
    {
        private protected SerializedValidationMessage()
        {
        }

        /// <summary>What JSON serialization writes as <c>Parameters</c>: <see cref="ValidationMessage.RedactedParameters"/>.</summary>
        [JsonInclude]
        protected IReadOnlyList<string> Parameters => SerializedParameters;

        /// <summary>
        /// What JSON serialization writes as <c>RawParameters</c>: the raw values as given when the key marks nothing
        /// sensitive, else the resolved values by position with every sensitive one redacted.
        /// </summary>
        [JsonInclude]
        protected object?[]? RawParameters => SerializedRawParameters;

        /// <summary>What JSON serialization writes as <c>NamedParameters</c>: <see cref="ValidationMessage.RedactedNamedParameters"/>.</summary>
        [JsonInclude]
        protected IReadOnlyDictionary<string, object?> NamedParameters => SerializedNamedParameters;

        /// <summary>What JSON serialization writes as <c>Field</c>: <see cref="ValidationMessage.RedactedField"/>.</summary>
        [JsonInclude]
        protected string? Field => SerializedField;

        private protected abstract IReadOnlyList<string> SerializedParameters { get; }

        private protected abstract object?[]? SerializedRawParameters { get; }

        private protected abstract IReadOnlyDictionary<string, object?> SerializedNamedParameters { get; }

        private protected abstract string? SerializedField { get; }
    }
}
