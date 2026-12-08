using System.Collections;
using System.Collections.Generic;

namespace JV.ResultUtilities.ValidationMessage
{
    /// <summary>
    /// The parameters a caller passed, plus the items of an enumerable read exactly once. Validation and
    /// resolution both work from the same items, so a sequence that can only be enumerated once (a generator,
    /// a stream reader) is not asked for its items twice.
    /// </summary>
    internal readonly struct ParameterSnapshot
    {
        private ParameterSnapshot(object? value, List<object>? items)
        {
            Value = value;
            Items = items;
        }

        /// <summary>The parameters as the caller passed them.</summary>
        public object? Value { get; }

        /// <summary>
        /// The items of <see cref="Value"/> when it is an enumerable that no earlier branch handles (anything but
        /// <see cref="T:object[]"/>, <see cref="string"/> and <c>IDictionary&lt;string, object&gt;</c>); otherwise null.
        /// </summary>
        public List<object>? Items { get; }

        public static ParameterSnapshot Of(object? value)
        {
            if (value is null or object[] or string or IDictionary<string, object>)
                return new ParameterSnapshot(value, null);

            if (value is IEnumerable enumerable)
                return new ParameterSnapshot(value, ReadItems(enumerable));

            return new ParameterSnapshot(value, null);
        }

        private static List<object> ReadItems(IEnumerable enumerable)
        {
            var list = new List<object>();
            foreach (var item in enumerable) list.Add(item);
            return list;
        }
    }
}
