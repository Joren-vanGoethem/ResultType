using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Text.Json.Serialization;

namespace JV.ResultUtilities.ValidationMessage
{
    /// <summary>
    /// One failure: a key and its parameters. JSON serialization writes <see cref="ValidationParameter.RedactedValue"/>
    /// for every value the key marks sensitive, under the usual member names (see <see cref="SerializedValidationMessage"/>);
    /// the properties keep the real values in code.
    /// </summary>
    public class ValidationMessage : SerializedValidationMessage
    {
        public string TranslationKey { get; }

        /// <summary>
        /// The formatted parameter values, one per declared parameter. Holds the real value of a sensitive parameter;
        /// JSON serialization writes <see cref="RedactedParameters"/> under this name instead.
        /// </summary>
        [JsonIgnore]
        public new string[] Parameters { get; }

        public ValidationKeyDefinition KeyDefinition { get; }

        /// <summary>
        /// The original typed parameter values before string formatting.
        /// Null when parameters were not preserved (e.g., lenient creation with no params).
        /// JSON serialization writes these values as given when the key marks nothing sensitive, else the resolved
        /// values by position with every sensitive one replaced by <see cref="ValidationParameter.RedactedValue"/>.
        /// </summary>
        [JsonIgnore]
        public new object?[]? RawParameters { get; }

        /// <summary>
        /// The raw parameter values keyed by the parameter names declared on <see cref="KeyDefinition"/>,
        /// with defaults applied — the same values <see cref="Parameters"/> holds, before formatting and
        /// with their names attached. This is what a structured error body should serialise: a client
        /// can read <c>parameters.maximum</c> instead of guessing which <c>{n}</c> placeholder it was.
        /// For a lenient message, names are matched by position and any surplus value is keyed by its index.
        /// JSON serialization writes <see cref="RedactedNamedParameters"/> under this name instead.
        /// </summary>
        [JsonIgnore]
        public new IReadOnlyDictionary<string, object?> NamedParameters { get; }

        /// <summary>
        /// <see cref="Parameters"/> with every sensitive value (see <see cref="ValidationParameter.IsSensitive"/>)
        /// replaced by <see cref="ValidationParameter.RedactedValue"/>. This is what <see cref="MapToErrorMessage"/>,
        /// and through it the exception message and <c>ToStringWithParameters()</c>, render. Holds the same values
        /// as <see cref="Parameters"/> when the key marks nothing sensitive. Use it, not <see cref="Parameters"/>,
        /// when writing parameters to a log or to a client that should not see secrets. Not serialized: JSON writes
        /// these values as <c>Parameters</c>.
        /// </summary>
        [JsonIgnore]
        public IReadOnlyList<string> RedactedParameters { get; }

        /// <summary>
        /// <see cref="NamedParameters"/> with every sensitive value replaced by
        /// <see cref="ValidationParameter.RedactedValue"/>: what the ASP.NET Core problem body's
        /// <c>validation[].parameters</c> echoes. Holds the same entries as <see cref="NamedParameters"/> when the
        /// key marks nothing sensitive. Not serialized: JSON writes these entries as <c>NamedParameters</c>.
        /// </summary>
        [JsonIgnore]
        public IReadOnlyDictionary<string, object?> RedactedNamedParameters { get; }

        /// <summary>
        /// The field this message failed on, or null when nothing names one. The first of these that is set wins:
        /// the field <see cref="AtField"/> attached to this message; the value of the parameter the key marks with
        /// <see cref="ValidationKeyDefinition.WithFieldParameter"/>, unless it is empty or whitespace; the key's
        /// static <see cref="ValidationKeyDefinition.FieldName"/>. The value is kept as given, e.g. <c>tags[2]</c>
        /// or <c>/steps/3/target</c>; <see cref="FieldPath"/> converts between the two forms. This is what the
        /// ASP.NET Core problem body groups <c>errors</c> by and puts in <c>validation[].field</c>.
        /// JSON serialization writes <see cref="RedactedField"/> under this name instead.
        /// </summary>
        [JsonIgnore]
        public new string? Field { get; private set; }

        /// <summary>
        /// <see cref="Field"/>, or <see cref="ValidationParameter.RedactedValue"/> when it is the value of a field
        /// parameter the key marks sensitive. A field from <see cref="AtField"/> or
        /// <see cref="ValidationKeyDefinition.FieldName"/> is never redacted: the code that names it chose to show
        /// it. This is what the problem body renders. Not serialized: JSON writes this value as <c>Field</c>.
        /// </summary>
        [JsonIgnore]
        public string? RedactedField { get; private set; }

        /// <summary>What JSON writes as <c>RawParameters</c>; see <see cref="RawParameters"/>.</summary>
        private readonly object?[]? _serializedRawParameters;

        private protected override IReadOnlyList<string> SerializedParameters => RedactedParameters;

        private protected override object?[]? SerializedRawParameters => _serializedRawParameters;

        private protected override IReadOnlyDictionary<string, object?> SerializedNamedParameters => RedactedNamedParameters;

        private protected override string? SerializedField => RedactedField;

        /// <summary>
        /// Returns a copy of this message whose <see cref="Field"/> is <paramref name="field"/>, ahead of the key's
        /// field parameter and <see cref="ValidationKeyDefinition.FieldName"/>. The message itself does not change;
        /// the copy keeps its runtime type, key and parameters. Calling it on the copy replaces the field.
        /// </summary>
        /// <exception cref="ArgumentException"><paramref name="field"/> is null, empty or whitespace.</exception>
        public ValidationMessage AtField(string field)
        {
            if (string.IsNullOrWhiteSpace(field))
                throw new ArgumentException($"'{nameof(field)}' cannot be null or whitespace.", nameof(field));

            // A shallow copy is a full copy: every member is immutable, and it keeps a subclass's type and state.
            var copy = (ValidationMessage)MemberwiseClone();
            copy.Field = field;
            copy.RedactedField = field;
            return copy;
        }

        /// <summary>
        /// Creates a message from parameters typed as <see cref="object"/>, reading an object's runtime type.
        /// A subclass that passes positional values or null binds to the <c>object?[]</c> overload instead.
        /// </summary>
        [RequiresUnreferencedCode(TrimAnnotations.ObjectParameters)]
        protected ValidationMessage(ValidationKeyDefinition keyDefinition, object? parameters)
            : this(keyDefinition, ParameterSnapshot.OfRuntimeType(parameters))
        {
        }

        /// <summary>
        /// Creates a message from positional parameters, one per declared parameter, or the defaults when
        /// <paramref name="parameters"/> is null. Safe in a trimmed or Native AOT app.
        /// </summary>
        protected ValidationMessage(ValidationKeyDefinition keyDefinition, object?[]? parameters)
            : this(keyDefinition, ParameterSnapshot.Of(parameters))
        {
        }

        private ValidationMessage(ValidationKeyDefinition keyDefinition, ParameterSnapshot snapshot)
        {
            if (keyDefinition == null) throw new ArgumentNullException(nameof(keyDefinition));
            if (!keyDefinition.ValidateSnapshot(snapshot))
            {
                // Named after the public argument, which is what the caller passed.
                throw new ArgumentException(
                    $"Parameters do not match the required definition. Expected {keyDefinition.Parameters.Count} parameters of types: {string.Join(", ", keyDefinition.Parameters.Select(p => $"{p.Name} ({p.Type})"))}. Received {CountReceived(snapshot)} parameters.{snapshot.StaticTypeHint()}",
                    "parameters");
            }

            KeyDefinition = keyDefinition;
            TranslationKey = keyDefinition.TranslationKey;
            // Validated just above, from the same snapshot; the public ResolveParameterValues would validate
            // a second time and enumerate a sequence again.
            var resolved = keyDefinition.ResolveValidatedSnapshot(snapshot);
            Parameters = new string[resolved.Length];
            for (var i = 0; i < resolved.Length; i++)
                Parameters[i] = keyDefinition.Parameters[i].FormatValue(resolved[i]!);

            var parameters = snapshot.Value;
            RawParameters = parameters is object[] arr ? arr : parameters != null ? [parameters] : null;
            NamedParameters = ZipNames(keyDefinition, resolved);
            (RedactedParameters, RedactedNamedParameters) = Redact(keyDefinition, Parameters, NamedParameters);
            _serializedRawParameters = RedactRaw(keyDefinition, RawParameters, resolved);
            (Field, RedactedField) = ResolveField(keyDefinition, Parameters);
        }

        /// <summary>
        /// The parameter count the mismatch message reports: the array length, the collection count, or the
        /// number of public properties on any other object.
        /// </summary>
        private static int CountReceived(ParameterSnapshot snapshot)
        {
            if (snapshot.Value is object[] pArray) return pArray.Length;
            if (snapshot.Value is System.Collections.ICollection col) return col.Count;

            return snapshot.PublicPropertyCount();
        }

        private readonly record struct LenientMarker;

        private ValidationMessage(ValidationKeyDefinition keyDefinition, object?[]? rawParameters, LenientMarker _)
        {
            if (keyDefinition == null) throw new ArgumentNullException(nameof(keyDefinition));

            KeyDefinition = keyDefinition;
            TranslationKey = keyDefinition.TranslationKey;
            RawParameters = rawParameters;

            if (rawParameters != null)
                Parameters = rawParameters.Select(InvariantText.Of).ToArray();
            else
                Parameters = [];

            NamedParameters = ZipNames(keyDefinition, rawParameters ?? []);
            (RedactedParameters, RedactedNamedParameters) = Redact(keyDefinition, Parameters, NamedParameters);
            _serializedRawParameters = RedactRaw(keyDefinition, rawParameters, rawParameters ?? []);
            (Field, RedactedField) = ResolveField(keyDefinition, Parameters);
        }

        /// <summary>
        /// The <see cref="Field"/> and <see cref="RedactedField"/> of a new message: the formatted value of the
        /// key's field parameter when the message has a non-blank one, else the key's static field name.
        /// </summary>
        private static (string?, string?) ResolveField(ValidationKeyDefinition keyDefinition, string[] parameters)
        {
            var index = keyDefinition.FieldParameterIndex;
            if (index < 0 || index >= parameters.Length || string.IsNullOrWhiteSpace(parameters[index]))
                return (keyDefinition.FieldName, keyDefinition.FieldName);

            var value = parameters[index];
            return (value, keyDefinition.IsSensitiveAt(index) ? ValidationParameter.RedactedValue : value);
        }

        private static IReadOnlyDictionary<string, object?> ZipNames(ValidationKeyDefinition keyDefinition, object?[] values)
        {
            var named = new Dictionary<string, object?>(values.Length);
            for (var i = 0; i < values.Length; i++)
                named[NameAt(keyDefinition, i)] = values[i];

            return named;
        }

        /// <summary>The declared name of position <paramref name="index"/>, or the index itself for a surplus lenient value.</summary>
        private static string NameAt(ValidationKeyDefinition keyDefinition, int index) =>
            index < keyDefinition.Parameters.Count ? keyDefinition.Parameters[index].Name : InvariantText.Of(index);

        /// <summary>
        /// The redacted forms of <paramref name="parameters"/> and <paramref name="named"/>. A key that marks
        /// nothing sensitive gets the unredacted collections back, so it pays for no copy.
        /// </summary>
        private static (IReadOnlyList<string>, IReadOnlyDictionary<string, object?>) Redact(
            ValidationKeyDefinition keyDefinition, string[] parameters, IReadOnlyDictionary<string, object?> named)
        {
            if (!keyDefinition.HasSensitiveParameters)
                return (parameters, named);

            var redacted = new string[parameters.Length];
            var redactedNamed = new Dictionary<string, object?>(named);
            for (var i = 0; i < parameters.Length; i++)
            {
                var sensitive = keyDefinition.IsSensitiveAt(i);
                redacted[i] = sensitive ? ValidationParameter.RedactedValue : parameters[i];
                if (sensitive)
                    redactedNamed[NameAt(keyDefinition, i)] = ValidationParameter.RedactedValue;
            }

            return (redacted, redactedNamed);
        }

        /// <summary>
        /// What JSON writes as <c>RawParameters</c>. A key that marks nothing sensitive, and a message that kept no
        /// raw values, get <paramref name="raw"/> back unchanged. Otherwise the <paramref name="resolved"/> values by position, each sensitive one replaced
        /// by <see cref="ValidationParameter.RedactedValue"/>: <paramref name="raw"/> cannot be redacted in place,
        /// because an object or dictionary passed as the parameters is a single element that carries every value.
        /// </summary>
        private static object?[]? RedactRaw(ValidationKeyDefinition keyDefinition, object?[]? raw, object?[] resolved)
        {
            if (raw == null || !keyDefinition.HasSensitiveParameters)
                return raw;

            var redacted = new object?[resolved.Length];
            for (var i = 0; i < resolved.Length; i++)
                redacted[i] = keyDefinition.IsSensitiveAt(i) ? ValidationParameter.RedactedValue : resolved[i];

            return redacted;
        }

        /// <summary>
        /// Creates a message from <paramref name="parameters"/> typed as <see cref="object"/>: a single value, a
        /// dictionary, an enumerable or an object whose runtime type's public properties name the values.
        /// A call with an anonymous object binds to <see cref="Create{TArgs}"/> instead; this overload is what an
        /// <see cref="object"/>-typed variable binds to.
        /// </summary>
        [RequiresUnreferencedCode(TrimAnnotations.ObjectParameters)]
        public static ValidationMessage Create(ValidationKeyDefinition keyDefinition, object? parameters)
        {
            return new ValidationMessage(keyDefinition, ParameterSnapshot.OfRuntimeType(parameters));
        }

        /// <summary>Creates a message from positional parameters, one per declared parameter. Safe when trimmed.</summary>
        public static ValidationMessage Create(ValidationKeyDefinition keyDefinition, params object?[]? parameters)
        {
            return new ValidationMessage(keyDefinition, ParameterSnapshot.Of(parameters));
        }

        /// <summary>
        /// Creates a message from a value whose static type is known: an anonymous object, a dictionary, an
        /// enumerable or a single value. Properties are read from <typeparamref name="TArgs"/>, whose annotation
        /// makes the trimmer keep them, so <c>Create(key, new { max = 5 })</c> is safe in a trimmed or Native AOT
        /// app. The properties come from the static type, not the runtime type: a value typed as a base class
        /// or interface is read through that type's properties, an interface's inherited interfaces are not read,
        /// and a generic caller whose own type argument is <see cref="object"/> reads no properties. Call
        /// <see cref="Create(ValidationKeyDefinition, object)"/> with an <see cref="object"/>-typed value to read
        /// the runtime type instead.
        /// </summary>
        public static ValidationMessage Create<[DynamicallyAccessedMembers(TrimAnnotations.ParameterProperties)] TArgs>(
            ValidationKeyDefinition keyDefinition, TArgs parameters)
        {
            return new ValidationMessage(keyDefinition, ParameterSnapshot.Of(parameters));
        }

        /// <summary>Creates a message from an already-taken snapshot, for callers inside the library.</summary>
        internal static ValidationMessage FromSnapshot(ValidationKeyDefinition keyDefinition, ParameterSnapshot snapshot)
        {
            return new ValidationMessage(keyDefinition, snapshot);
        }

        /// <summary>
        /// Creates a ValidationMessage without parameter type validation.
        /// Parameters are converted to strings: <see cref="IFormattable"/> values with the invariant culture,
        /// other values with their own ToString(), and null becomes an empty string.
        /// </summary>
        public static ValidationMessage CreateLenient(ValidationKeyDefinition keyDefinition, params object?[]? parameters)
        {
            return new ValidationMessage(keyDefinition, parameters, default(LenientMarker));
        }

        /// <summary>
        /// <c>ValidationKey: {key} Parameters: {p1, p2}</c>, or the key alone when there are no parameters: the text
        /// of a <c>ResultException</c> and of <c>ToStringWithParameters()</c>. Sensitive values show as
        /// <see cref="ValidationParameter.RedactedValue"/> (see <see cref="RedactedParameters"/>).
        /// </summary>
        public string MapToErrorMessage()
        {
            if (RedactedParameters.Count > 0)
                return
                    $"ValidationKey: {TranslationKey} Parameters: {string.Join(", ", RedactedParameters).Replace("{", "{{").Replace("}", "}}")}";

            return $"ValidationKey: {TranslationKey}";
        }
    }
}
