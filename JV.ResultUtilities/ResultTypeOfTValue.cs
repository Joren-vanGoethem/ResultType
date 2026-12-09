using System.ComponentModel;
using System.Text.Json.Serialization;

namespace JV.ResultUtilities
{
    /// <summary>
    /// The value-carrying base of <see cref="Result{TValue}"/>; it exists for JSON serialization only.
    /// System.Text.Json reads every public getter, and <see cref="Result{TValue}.Value"/> throws on a failed result.
    /// That property is <c>[JsonIgnore]</c> and hides the protected <see cref="Value"/> declared here, which the
    /// serializer reads in its place: with reflection and through a source-generated <c>JsonSerializerContext</c>,
    /// under the same name, position and naming policy. A failed result therefore writes <c>Value</c> as
    /// <c>default(TValue)</c> instead of throwing. Not meant to be derived from or referenced directly.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public abstract class ResultType<TValue> : ResultType
    {
        private protected readonly TValue _value;

        private protected ResultType(TValue value) => _value = value;

        /// <summary>The value on success and <c>default</c> on failure; what JSON serialization writes as <c>Value</c>.</summary>
        [JsonInclude]
        protected TValue Value => _value;
    }
}
