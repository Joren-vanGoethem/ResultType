namespace JV.ResultUtilities.Testing;

/// <summary>
/// Reads the <c>{n}</c> placeholder indices of a composite format string the way <see cref="string.Format(string, object[])"/>
/// does: <c>{{</c> and <c>}}</c> are escaped braces, and <c>{0,5}</c> or <c>{0:N2}</c> still use index 0.
/// </summary>
internal static class FormatPlaceholders
{
    /// <summary>
    /// The distinct placeholder indices of <paramref name="format"/>, ascending; null when <paramref name="format"/>
    /// is not a valid format string (an unmatched brace or a placeholder without an index), which
    /// <see cref="string.Format(string, object[])"/> rejects with a <see cref="FormatException"/>.
    /// </summary>
    public static SortedSet<int>? PlaceholderIndices(string format)
    {
        var indices = new SortedSet<int>();
        var i = 0;
        while (i < format.Length)
        {
            i = Step(format, i, indices);
            if (i < 0)
                return null;
        }

        return indices;
    }

    /// <summary>Consumes one character, escaped brace or placeholder at <paramref name="i"/>; returns the next position, or -1 when malformed.</summary>
    private static int Step(string format, int i, SortedSet<int> indices)
    {
        var c = format[i];
        var escaped = i + 1 < format.Length && format[i + 1] == c;
        if (c is not ('{' or '}'))
            return i + 1;
        if (escaped)
            return i + 2;
        if (c == '}')
            return -1;

        return ReadPlaceholder(format, i + 1, indices);
    }

    /// <summary>Reads <c>index[,alignment][:format]}</c> starting after the opening brace.</summary>
    private static int ReadPlaceholder(string format, int start, SortedSet<int> indices)
    {
        var end = start;
        while (end < format.Length && char.IsAsciiDigit(format[end]))
            end++;

        var close = format.IndexOf('}', end);
        if (end == start || close < 0 || !IsValidTail(format.AsSpan(end, close - end)))
            return -1;

        indices.Add(int.Parse(format.AsSpan(start, end - start), System.Globalization.CultureInfo.InvariantCulture));
        return close + 1;
    }

    /// <summary>What may follow the index: nothing, spaces, <c>,alignment</c> and/or <c>:format</c>, but no opening brace.</summary>
    private static bool IsValidTail(ReadOnlySpan<char> tail)
    {
        var trimmed = tail.TrimStart(' ');
        return !trimmed.Contains('{') && (trimmed.IsEmpty || trimmed[0] is ',' or ':');
    }
}
