using System;
using System.Text;

namespace JV.ResultUtilities.ValidationMessage
{
    /// <summary>
    /// Converts a field between its name form, <c>references[0].url</c>, and its RFC 6901 JSON pointer form,
    /// <c>/references/0/url</c>. A name is a dotted path: each <c>.</c>-separated part and each <c>[…]</c> index is
    /// one pointer segment. A pointer starts with <c>/</c>; each segment escapes <c>~</c> as <c>~0</c> and <c>/</c>
    /// as <c>~1</c>. <c>ToJsonPointer(ToName(p))</c> gives back <c>p</c> for every pointer whose segments contain
    /// no <c>]</c>.
    /// </summary>
    public static class FieldPath
    {
        /// <summary>
        /// The JSON pointer for <paramref name="field"/>: <c>tags[2]</c> → <c>/tags/2</c>,
        /// <c>references[0].url</c> → <c>/references/0/url</c>, <c>a/b</c> → <c>/a~1b</c>. A value that starts with
        /// <c>/</c> is already a pointer and comes back unchanged, as does the empty string (the whole document).
        /// The text inside brackets is one segment as written, dots included; an unclosed <c>[</c> runs to the end.
        /// </summary>
        public static string ToJsonPointer(string field)
        {
            ArgumentNullException.ThrowIfNull(field);
            if (field.Length == 0 || field[0] == '/')
                return field;

            var pointer = new StringBuilder(field.Length + 8);
            var i = 0;
            while (i < field.Length)
            {
                var (segment, next) = field[i] == '[' ? ReadIndex(field, i) : ReadName(field, i);
                pointer.Append('/').Append(Escape(segment));
                i = next < field.Length && field[next] == '.' ? next + 1 : next;
            }

            return pointer.ToString();
        }

        /// <summary>
        /// The name for <paramref name="pointer"/>: <c>/tags/2</c> → <c>tags[2]</c>, <c>/references/0/url</c> →
        /// <c>references[0].url</c>, <c>/a~1b</c> → <c>[a/b]</c>. A numeric segment becomes an index; an empty
        /// segment, and one that contains <c>.</c>, <c>/</c>, <c>[</c> or <c>]</c>, is bracketed so it stays one
        /// segment. A value that does
        /// not start with <c>/</c> is already a name and comes back unchanged.
        /// </summary>
        public static string ToName(string pointer)
        {
            ArgumentNullException.ThrowIfNull(pointer);
            if (pointer.Length == 0 || pointer[0] != '/')
                return pointer;

            var name = new StringBuilder(pointer.Length);
            var segments = pointer.Substring(1).Split('/');
            for (var i = 0; i < segments.Length; i++)
                AppendNameSegment(name, Unescape(segments[i]), first: i == 0);

            return name.ToString();
        }

        private static (string Segment, int Next) ReadIndex(string field, int open)
        {
            var close = field.IndexOf(']', open + 1);
            if (close < 0)
                return (field.Substring(open + 1), field.Length);

            return (field.Substring(open + 1, close - open - 1), close + 1);
        }

        private static (string Segment, int Next) ReadName(string field, int start)
        {
            var end = field.IndexOfAny(['.', '['], start);
            if (end < 0)
                end = field.Length;

            return (field.Substring(start, end - start), end);
        }

        private static void AppendNameSegment(StringBuilder name, string segment, bool first)
        {
            // An empty segment is bracketed too, so "/" (the member named "") does not collapse to "".
            if (segment.Length == 0 || IsIndex(segment) || segment.IndexOfAny(['.', '/', '[', ']']) >= 0)
            {
                name.Append('[').Append(segment).Append(']');
                return;
            }

            if (!first)
                name.Append('.');
            name.Append(segment);
        }

        private static bool IsIndex(string segment)
        {
            if (segment.Length == 0)
                return false;

            foreach (var c in segment)
            {
                if (c is < '0' or > '9')
                    return false;
            }

            return true;
        }

        // RFC 6901 §3: "~" first, so the "~" that "~1" introduces is not escaped again.
        private static string Escape(string segment) => segment.Replace("~", "~0").Replace("/", "~1");

        // RFC 6901 §4: "~1" first, so "~01" becomes "~1" and not "/".
        private static string Unescape(string segment) => segment.Replace("~1", "/").Replace("~0", "~");
    }
}
