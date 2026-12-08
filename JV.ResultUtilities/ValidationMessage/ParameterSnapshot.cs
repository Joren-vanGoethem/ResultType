using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;

namespace JV.ResultUtilities.ValidationMessage
{
    /// <summary>
    /// The parameters a caller passed, plus the items of an enumerable read exactly once. Validation and
    /// resolution both work from the same items, so a sequence that can only be enumerated once (a generator,
    /// a stream reader) is not asked for its items twice.
    /// </summary>
    internal readonly struct ParameterSnapshot
    {
        private ParameterSnapshot(object? value, List<object>? items, [DynamicallyAccessedMembers(TrimAnnotations.ParameterProperties)] Type? propertySource)
        {
            Value = value;
            Items = items;
            PropertySource = propertySource;
        }

        /// <summary>The parameters as the caller passed them.</summary>
        public object? Value { get; }

        /// <summary>
        /// The items of <see cref="Value"/> when it is an enumerable that no earlier branch handles (anything but
        /// <see cref="T:object[]"/>, <see cref="string"/> and <c>IDictionary&lt;string, object&gt;</c>); otherwise null.
        /// </summary>
        public List<object>? Items { get; }

        /// <summary>
        /// The type whose public properties name the values when <see cref="Value"/> is read as a property bag:
        /// the static type for a generic entry point, the runtime type for an <see cref="object"/>-typed one.
        /// </summary>
        [DynamicallyAccessedMembers(TrimAnnotations.ParameterProperties)]
        private Type? PropertySource { get; }

        /// <summary>
        /// Snapshots <paramref name="value"/> and reads properties from <typeparamref name="TArgs"/>, whose
        /// annotation makes the trimmer keep them. An anonymous object's static type is its runtime type.
        /// </summary>
        public static ParameterSnapshot Of<[DynamicallyAccessedMembers(TrimAnnotations.ParameterProperties)] TArgs>(TArgs value) =>
            Of(value, typeof(TArgs));

        /// <summary>Snapshots <paramref name="value"/> and reads properties from its runtime type.</summary>
        [RequiresUnreferencedCode(TrimAnnotations.ObjectParameters)]
        public static ParameterSnapshot OfRuntimeType(object? value) => Of(value, value?.GetType());

        /// <summary>
        /// The readable properties of <see cref="PropertySource"/> and their values on <see cref="Value"/>, or
        /// null when there are none to read.
        /// </summary>
        public Dictionary<string, object?>? ReadProperties()
        {
            if (Value is null || PropertySource is null)
                return null;

            var properties = TypePropertyCache.GetReadableProperties(PropertySource);
            if (properties.Length == 0)
                return null;

            var source = Value;
            return properties.ToDictionary(p => p.Name, p => p.GetValue(source));
        }

        /// <summary>
        /// The number of public properties of <see cref="PropertySource"/>, indexers included; 0 when there is no
        /// <see cref="Value"/>.
        /// </summary>
        public int PublicPropertyCount()
        {
            if (Value is null || PropertySource is null)
                return 0;

            return TypePropertyCache.GetPublicPropertyCount(PropertySource);
        }

        /// <summary>
        /// Explains a mismatch caused by reading properties from a static type that is not the runtime type — a
        /// base class, an interface, or <see cref="object"/> in a generic pass-through — or an empty string when
        /// the properties came from the runtime type, or the value was not read as a property bag at all.
        /// </summary>
        public string StaticTypeHint()
        {
            if (!ReadsPropertiesFromAnotherType())
                return "";

            return $" The parameters were read through the public properties of their static type '{PropertySource!.Name}', " +
                   $"not of their runtime type '{Value!.GetType().Name}'. Pass a value typed as the concrete type, or call " +
                   "the object-typed overload, for example ValidationMessage.Create(key, (object?)value).";
        }

        private bool ReadsPropertiesFromAnotherType()
        {
            if (Value is null or object[] or string or IDictionary<string, object> || PropertySource is null)
                return false;

            // A boxed int? reports int as its runtime type; that is the same type, not a static-type read.
            var staticType = Nullable.GetUnderlyingType(PropertySource) ?? PropertySource;
            return staticType != Value.GetType();
        }

        private static ParameterSnapshot Of(object? value, [DynamicallyAccessedMembers(TrimAnnotations.ParameterProperties)] Type? propertySource)
        {
            if (value is null or object[] or string or IDictionary<string, object>)
                return new ParameterSnapshot(value, null, propertySource);

            if (value is IEnumerable enumerable)
                return new ParameterSnapshot(value, ReadItems(enumerable), propertySource);

            return new ParameterSnapshot(value, null, propertySource);
        }

        private static List<object> ReadItems(IEnumerable enumerable)
        {
            var list = new List<object>();
            foreach (var item in enumerable) list.Add(item);
            return list;
        }
    }
}
