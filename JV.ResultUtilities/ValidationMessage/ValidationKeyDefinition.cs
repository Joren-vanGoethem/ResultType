using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Linq;

namespace JV.ResultUtilities.ValidationMessage
{
    public class ValidationKeyDefinition
    {
        private static readonly IReadOnlyDictionary<string, object> EmptyMetadata =
            new Dictionary<string, object>();

        public string Key { get; }
        public string TranslationKey { get; }
        public IReadOnlyList<ValidationParameter> Parameters { get; }

        /// <summary>
        /// Optional field name associated with this validation key, useful for mapping errors to form fields.
        /// </summary>
        public string? FieldName { get; }

        /// <summary>
        /// Arbitrary, immutable metadata attached to this key by the code that declares it — for example the
        /// HTTP status an API layer should answer with, or a severity. The core library never reads it;
        /// it exists so a key can carry meaning that only a consuming layer interprets, without that layer
        /// having to keep a second registry keyed on the key string.
        /// </summary>
        public IReadOnlyDictionary<string, object> Metadata { get; }

        private ValidationKeyDefinition(string key, string translationKey,
            IEnumerable<ValidationParameter> parameters, string? fieldName = null,
            IReadOnlyDictionary<string, object>? metadata = null)
        {
            Key = key ?? throw new ArgumentNullException(nameof(key));
            TranslationKey = translationKey ?? throw new ArgumentNullException(nameof(translationKey));
            Parameters = parameters?.ToList().AsReadOnly() ?? new List<ValidationParameter>().AsReadOnly();
            FieldName = fieldName;
            Metadata = metadata ?? EmptyMetadata;
        }

        /// <summary>
        /// Sets the field name associated with this validation key.
        /// </summary>
        public ValidationKeyDefinition WithFieldName(string fieldName)
        {
            if (string.IsNullOrWhiteSpace(fieldName))
                throw new ArgumentException($"'{nameof(fieldName)}' cannot be null or whitespace.", nameof(fieldName));

            return new ValidationKeyDefinition(Key, TranslationKey, Parameters, fieldName, Metadata);
        }

        /// <summary>
        /// Returns a copy of this key with <paramref name="value"/> stored under <paramref name="name"/> in
        /// <see cref="Metadata"/>. An existing entry with the same name is replaced.
        /// </summary>
        public ValidationKeyDefinition WithMetadata(string name, object value)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException($"'{nameof(name)}' cannot be null or whitespace.", nameof(name));
            if (value == null) throw new ArgumentNullException(nameof(value));

            var metadata = new Dictionary<string, object>(Metadata) { [name] = value };
            return new ValidationKeyDefinition(Key, TranslationKey, Parameters, FieldName, metadata);
        }

        /// <summary>
        /// Returns a copy of this key with <paramref name="parameter"/> appended to <see cref="Parameters"/>,
        /// keeping <see cref="FieldName"/> and <see cref="Metadata"/>. Every <c>With…Parameter</c> builder goes
        /// through here, so the builders can be called before or after <see cref="WithFieldName"/> and
        /// <see cref="WithMetadata"/> with the same result.
        /// </summary>
        internal ValidationKeyDefinition WithParameter(ValidationParameter parameter)
        {
            return new ValidationKeyDefinition(Key, TranslationKey, Parameters.Append(parameter), FieldName, Metadata);
        }

        /// <summary>
        /// Reads a metadata entry as <typeparamref name="T"/>. Returns false when the entry is absent or
        /// holds a value of another type.
        /// </summary>
        public bool TryGetMetadata<T>(string name, out T value)
        {
            if (Metadata.TryGetValue(name, out var stored) && stored is T typed)
            {
                value = typed;
                return true;
            }

            value = default!;
            return false;
        }

        public static ValidationKeyDefinition Create(string key, string translationKey)
        {
            return new ValidationKeyDefinition(key, translationKey, new List<ValidationParameter>());
        }

        public static ValidationKeyDefinition Create(string key) // usefull when key is also the translationKey
        {
            return new ValidationKeyDefinition(key, key, new List<ValidationParameter>());
        }

        public static ValidationKeyDefinition Create(string key, string translationKey,
            params ValidationParameter[] parameters)
        {
            return new ValidationKeyDefinition(key, translationKey, parameters);
        }

        public static ValidationKeyDefinition Create(string key, params ValidationParameter[] parameters)
        {
            return new ValidationKeyDefinition(key, key, parameters);
        }

        /// <summary>
        /// True when <paramref name="parameters"/> — positional array, single value, dictionary, anonymous object
        /// or other enumerable — fills every declared parameter with a valid value.
        /// </summary>
        [RequiresUnreferencedCode(TrimAnnotations.ObjectParameters)]
        public bool ValidateParameters(object? parameters) => ValidateSnapshot(ParameterSnapshot.OfRuntimeType(parameters));

        /// <summary>
        /// <see cref="ValidateParameters(object)"/> for a value whose static type is known. An anonymous object's
        /// properties are read from <typeparamref name="TArgs"/>, which the trimmer keeps, so the call is safe in
        /// a trimmed or Native AOT app. A value typed as a base class is read through that base class's properties.
        /// </summary>
        public bool ValidateParameters<[DynamicallyAccessedMembers(TrimAnnotations.ParameterProperties)] TArgs>(TArgs parameters) =>
            ValidateSnapshot(ParameterSnapshot.Of(parameters));

        /// <summary>
        /// <see cref="ValidateParameters(object)"/> on parameters whose enumerable items were already read once, so a
        /// caller that validates and then resolves does not enumerate a one-shot sequence twice.
        /// </summary>
        internal bool ValidateSnapshot(ParameterSnapshot snapshot)
        {
            return ClassifySnapshot(snapshot) switch
            {
                ParameterShape.Defaults => Parameters.All(p => p.DefaultValue != null && p.ValidateValue(p.DefaultValue)),
                ParameterShape.Positional => ValidatePositional(PositionalValues(snapshot)),
                ParameterShape.SingleString => ValidateSingleString(snapshot.Value!),
                ParameterShape.Dictionary => ValidateNamed((IDictionary<string, object>)snapshot.Value!),
                // ClassifySnapshot only picks this shape after the target parameter accepted the whole value.
                ParameterShape.SingleValue => true,
                ParameterShape.Properties => snapshot.ReadProperties() is { } properties && ValidateNamed(properties),
                var shape => throw new UnreachableException($"Unhandled parameter shape {shape}.")
            };
        }

        /// <summary>
        /// How a supplied parameters value fills the declared <see cref="Parameters"/>.
        /// </summary>
        private enum ParameterShape
        {
            /// <summary>No value: every slot takes its default.</summary>
            Defaults,

            /// <summary>An <see cref="T:object[]"/>, or another enumerable with one item per declared parameter.</summary>
            Positional,

            /// <summary>A <see cref="string"/>: enumerable, but always one value.</summary>
            SingleString,

            /// <summary>An <c>IDictionary&lt;string, object&gt;</c> keyed by parameter name.</summary>
            Dictionary,

            /// <summary>A value the single target parameter accepts as a whole.</summary>
            SingleValue,

            /// <summary>Anything else: its public properties name the values.</summary>
            Properties
        }

        /// <summary>
        /// Decides how <paramref name="snapshot"/> fills the declared parameters. <see cref="ValidateSnapshot"/> and
        /// <see cref="ResolveValidatedSnapshot"/> both branch on this one decision, so a value validation accepts is
        /// resolved from the same source validation checked.
        /// </summary>
        private ParameterShape ClassifySnapshot(ParameterSnapshot snapshot)
        {
            var parameters = snapshot.Value;
            if (parameters == null)
                return ParameterShape.Defaults;

            if (parameters is object[])
                return ParameterShape.Positional;

            if (parameters is string) // Strings are enumerable but we want to treat them as single values
                return ParameterShape.SingleString;

            if (parameters is IDictionary<string, object>)
                return ParameterShape.Dictionary;

            // Any other enumerable is positional when it has one item per parameter
            if (snapshot.Items is { } items && items.Count == Parameters.Count)
                return ParameterShape.Positional;

            // Single-value check before properties: primitives like decimal, Guid and DateTime have properties
            // that would falsely match, and an enumerable the target parameter accepts is one value too
            if (HasSingleTargetParameter() && SingleTargetParameter().ValidateValue(parameters))
                return ParameterShape.SingleValue;

            return ParameterShape.Properties;
        }

        /// <summary>The positional values of a <see cref="ParameterShape.Positional"/> snapshot.</summary>
        private static IReadOnlyList<object> PositionalValues(ParameterSnapshot snapshot) =>
            snapshot.Value as object[] ?? (IReadOnlyList<object>)snapshot.Items!;

        private bool ValidatePositional(IReadOnlyList<object> values)
        {
            if (values.Count != Parameters.Count)
                return false;

            for (int i = 0; i < Parameters.Count; i++)
            {
                if (!Parameters[i].ValidateValue(values[i]))
                    return false;
            }

            return true;
        }

        private bool ValidateSingleString(object value)
        {
            // If it's a single value, it can only match if there is exactly one parameter or if there is exactly one parameter without a default value
            if (Parameters.Count(p => p.DefaultValue is null) != 1)
                return false;

            // Check the slot FillSingleValue puts the string in, not whichever parameter is declared first
            return SingleTargetParameter().ValidateValue(value);
        }

        private bool ValidateNamed<TValue>(IDictionary<string, TValue> values)
        {
            foreach (var parameter in Parameters)
            {
                if (!MatchesNamedValue(parameter, values))
                    return false;
            }

            return true;
        }

        private static bool MatchesNamedValue<TValue>(ValidationParameter parameter, IDictionary<string, TValue> values)
        {
            if (!values.TryGetValue(parameter.Name, out var value))
                return parameter.DefaultValue != null;

            return parameter.ValidateValue(value);
        }

        /// <summary>
        /// Resolves <paramref name="parameters"/> like <see cref="ResolveParameterValues(object)"/> and formats each
        /// value with the invariant culture.
        /// </summary>
        [RequiresUnreferencedCode(TrimAnnotations.ObjectParameters)]
        public string[] FormatParameters(object? parameters) => FormatSnapshot(ParameterSnapshot.OfRuntimeType(parameters));

        /// <summary>
        /// <see cref="FormatParameters(object)"/> for a value whose static type is known; safe in a trimmed or
        /// Native AOT app (see <see cref="ValidateParameters{TArgs}"/>).
        /// </summary>
        public string[] FormatParameters<[DynamicallyAccessedMembers(TrimAnnotations.ParameterProperties)] TArgs>(TArgs parameters) =>
            FormatSnapshot(ParameterSnapshot.Of(parameters));

        private string[] FormatSnapshot(ParameterSnapshot snapshot)
        {
            var values = ResolveSnapshot(snapshot);
            var result = new string[values.Length];
            for (int i = 0; i < values.Length; i++)
            {
                result[i] = Parameters[i].FormatValue(values[i]!);
            }

            return result;
        }

        /// <summary>
        /// Resolves the caller-supplied <paramref name="parameters"/> — positional array, single value,
        /// dictionary, anonymous object or other enumerable — into one raw value per declared
        /// <see cref="Parameters"/> entry, in declaration order, with defaults applied. This is the untyped
        /// counterpart of <see cref="FormatParameters(object)"/>; the two always agree on which value fills which slot.
        /// </summary>
        [RequiresUnreferencedCode(TrimAnnotations.ObjectParameters)]
        public object?[] ResolveParameterValues(object? parameters) => ResolveSnapshot(ParameterSnapshot.OfRuntimeType(parameters));

        /// <summary>
        /// <see cref="ResolveParameterValues(object)"/> for a value whose static type is known; safe in a trimmed
        /// or Native AOT app (see <see cref="ValidateParameters{TArgs}"/>).
        /// </summary>
        public object?[] ResolveParameterValues<[DynamicallyAccessedMembers(TrimAnnotations.ParameterProperties)] TArgs>(TArgs parameters) =>
            ResolveSnapshot(ParameterSnapshot.Of(parameters));

        private object?[] ResolveSnapshot(ParameterSnapshot snapshot)
        {
            if (!ValidateSnapshot(snapshot))
                // Named after the public methods' argument, which is what the caller passed.
                throw new ArgumentException(MismatchMessage(snapshot), "parameters");

            return ResolveValidatedSnapshot(snapshot);
        }

        private static string MismatchMessage(ParameterSnapshot snapshot)
        {
            const string mismatch = "Parameters do not match the required definition";
            var hint = snapshot.StaticTypeHint();
            if (hint.Length == 0)
                return mismatch;

            return mismatch + "." + hint;
        }

        /// <summary>
        /// <see cref="ResolveParameterValues(object)"/> without its <see cref="ValidateParameters(object)"/> call, for a caller
        /// that has just validated <paramref name="snapshot"/> with <see cref="ValidateSnapshot"/> and must not
        /// pay for it twice.
        /// </summary>
        internal object?[] ResolveValidatedSnapshot(ParameterSnapshot snapshot)
        {
            var result = new object?[Parameters.Count];
            FillResolvedValues(snapshot, result);
            EnsureAllResolved(snapshot.Value, result);
            return result;
        }

        private void FillResolvedValues(ParameterSnapshot snapshot, object?[] result)
        {
            var shape = ClassifySnapshot(snapshot);
            switch (shape)
            {
                case ParameterShape.Defaults:
                    FillDefaults(result);
                    return;
                case ParameterShape.Positional:
                    FillPositional(PositionalValues(snapshot), result);
                    return;
                case ParameterShape.SingleString:
                case ParameterShape.SingleValue:
                    FillSingleValue(snapshot.Value!, result);
                    return;
                case ParameterShape.Dictionary:
                    FillNamed((IDictionary<string, object>)snapshot.Value!, result);
                    return;
                case ParameterShape.Properties:
                    ResolveFromReflection(snapshot, result);
                    return;
                default:
                    throw new UnreachableException($"Unhandled parameter shape {shape}.");
            }
        }

        private void FillDefaults(object?[] result)
        {
            for (int i = 0; i < Parameters.Count; i++)
            {
                result[i] = Parameters[i].DefaultValue;
            }
        }

        private void FillPositional(IReadOnlyList<object> values, object?[] result)
        {
            for (int i = 0; i < Parameters.Count; i++)
            {
                result[i] = values[i] ?? Parameters[i].DefaultValue;
            }
        }

        private void FillNamed<TValue>(IDictionary<string, TValue> values, object?[] result)
        {
            for (int i = 0; i < Parameters.Count; i++)
            {
                var parameter = Parameters[i];
                values.TryGetValue(parameter.Name, out var value);
                result[i] = (object?)value ?? parameter.DefaultValue;
            }
        }

        private void EnsureAllResolved(object? parameters, object?[] result)
        {
            for (int i = 0; i < result.Length; i++)
            {
                if (result[i] == null)
                {
                    throw new InvalidOperationException(
                        $"Parameter '{Parameters[i].Name}' at index {i} was not resolved. " +
                        $"This indicates a mismatch between ValidateParameters and ResolveParameterValues for input type '{parameters?.GetType().FullName}'.");
                }
            }
        }

        /// <summary>
        /// Places a single supplied value into the one slot that has no default, and defaults everywhere else.
        /// </summary>
        private void FillSingleValue(object value, object?[] result)
        {
            var targetIndex = Parameters.Count == 1
                ? 0
                : Enumerable.Range(0, Parameters.Count).First(i => Parameters[i].DefaultValue == null);

            for (int i = 0; i < Parameters.Count; i++)
            {
                result[i] = i == targetIndex ? value : Parameters[i].DefaultValue;
            }
        }

        private void ResolveFromReflection(ParameterSnapshot snapshot, object?[] result)
        {
            if (snapshot.ReadProperties() is { } properties)
                FillNamed(properties, result);
        }

        /// <summary>
        /// True when a single supplied value has exactly one slot to fill: the key declares one parameter,
        /// or exactly one parameter without a default.
        /// </summary>
        private bool HasSingleTargetParameter() =>
            Parameters.Count == 1 || Parameters.Count(p => p.DefaultValue == null) == 1;

        private ValidationParameter SingleTargetParameter() =>
            Parameters.Count == 1 ? Parameters[0] : Parameters.First(p => p.DefaultValue == null);
    }
}