using System.Globalization;
using System.Text;
using JV.ResultUtilities.Extensions;
using JV.ResultUtilities.ValidationMessage;

namespace JV.ResultUtilities.Testing;

// Inside JV.ResultUtilities.* the bare name resolves to the ValidationMessage *namespace*; an alias
// declared inside this namespace takes precedence and restores the type.
using ValidationMessage = JV.ResultUtilities.ValidationMessage.ValidationMessage;

/// <summary>
/// Assertions on a <see cref="Result"/> or <see cref="Result{TValue}"/> for any test framework. A failed
/// assertion throws <see cref="ResultAssertionException"/> whose message lists every key the result carried,
/// with its named parameters, so the test output says what went wrong instead of "expected true". A parameter
/// the key marks sensitive (<c>WithSensitiveParameter</c>) prints as <c>"***"</c>.
/// </summary>
public static class ResultAssert
{
    /// <summary>Asserts that <paramref name="result"/> succeeded.</summary>
    /// <exception cref="ResultAssertionException">The result failed; the message lists its keys.</exception>
    public static void Succeeded(ResultType result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.IsFailure)
            throw Failure("Expected a successful result", result);
    }

    /// <summary>Asserts that <paramref name="result"/> succeeded and returns its value.</summary>
    /// <exception cref="ResultAssertionException">The result failed; the message lists its keys.</exception>
    public static TValue Succeeded<TValue>(Result<TValue> result)
    {
        Succeeded((ResultType)result);
        return result.Value;
    }

    /// <summary>
    /// Asserts that <paramref name="result"/> failed with at least one message for <paramref name="key"/>
    /// and returns the first such message, so the test can go on to check its parameters. Keys compare on
    /// <see cref="ValidationKeyDefinition.Key"/>, like <c>result.HasError(key)</c>.
    /// </summary>
    /// <exception cref="ResultAssertionException">
    /// The result succeeded or carries no message for <paramref name="key"/>; the message lists the keys it did carry.
    /// </exception>
    public static ValidationMessage HasError(ResultType result, ValidationKeyDefinition key)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(key);
        if (!result.HasError(key))
            throw Failure($"Expected a failed result with key '{key.Key}'", result);

        return result.MessagesFor(key).First();
    }

    /// <summary>
    /// Asserts that <paramref name="result"/> failed with exactly <paramref name="keys"/>: the same keys, each
    /// as many times as it is listed, in any order. Keys compare on <see cref="ValidationKeyDefinition.Key"/>.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="keys"/> is empty.</exception>
    /// <exception cref="ResultAssertionException">
    /// The result succeeded, misses a listed key or carries one that is not listed; the message names both sides.
    /// </exception>
    public static void FailedWithExactly(ResultType result, params ValidationKeyDefinition[] keys)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(keys);
        if (keys.Length == 0)
            throw new ArgumentException("List at least one key; use Succeeded to assert that a result has none.", nameof(keys));

        var expected = keys.Select(k => k?.Key ?? throw new ArgumentException("A key is null.", nameof(keys))).ToList();
        var missing = MultisetDifference(expected, result.ValidationMessages.Select(m => m.KeyDefinition.Key));
        var unexpected = MultisetDifference(result.ValidationMessages.Select(m => m.KeyDefinition.Key), expected);
        if (missing.Count == 0 && unexpected.Count == 0)
            return;

        var expectation = new StringBuilder($"Expected a failed result with exactly [{string.Join(", ", expected)}]");
        AppendKeyList(expectation, "missing", missing);
        AppendKeyList(expectation, "unexpected", unexpected);
        throw Failure(expectation.ToString(), result);
    }

    /// <summary>The items of <paramref name="left"/> left over after removing one occurrence per item of <paramref name="right"/>.</summary>
    private static List<string> MultisetDifference(IEnumerable<string> left, IEnumerable<string> right)
    {
        var remaining = left.ToList();
        foreach (var item in right)
            remaining.Remove(item);

        return remaining;
    }

    private static void AppendKeyList(StringBuilder text, string label, List<string> keys)
    {
        if (keys.Count == 0)
            return;

        text.Append($"; {label}: [{string.Join(", ", keys)}]");
    }

    private static ResultAssertionException Failure(string expectation, ResultType result)
        => new($"{expectation}, but {Describe(result)}");

    /// <summary>"it succeeded." or "it failed with 2 messages:" followed by one line per message.</summary>
    internal static string Describe(ResultType result)
    {
        if (result.IsSuccessful)
            return "it succeeded.";

        var messages = result.ValidationMessages;
        var text = new StringBuilder($"it failed with {messages.Count} message{(messages.Count == 1 ? "" : "s")}:");
        foreach (var message in messages)
            text.Append(Environment.NewLine).Append("  - ").Append(DescribeMessage(message));

        return text.ToString();
    }

    /// <summary>
    /// <c>User.NameTooLong [field Name] (Name: "a-very-long-name", MaxLength: 10)</c>: the translation key when it
    /// differs from the key, the field when one is set, then the parameters. Both the field and the parameters
    /// come from the redacted collections, so a sensitive value prints as <c>"***"</c> and never reaches test
    /// output or a CI log.
    /// </summary>
    private static string DescribeMessage(ValidationMessage message)
    {
        var key = message.KeyDefinition.Key;
        var text = new StringBuilder(key);
        if (message.TranslationKey != key)
            text.Append($" [translation key {message.TranslationKey}]");
        if (message.RedactedField != null)
            text.Append($" [field {message.RedactedField}]");

        if (message.RedactedNamedParameters.Count == 0)
            return text.ToString();

        var parameters = message.RedactedNamedParameters.Select(p => $"{p.Key}: {DescribeValue(p.Value)}");
        return text.Append($" ({string.Join(", ", parameters)})").ToString();
    }

    private static string DescribeValue(object? value) => value switch
    {
        null => "null",
        string text => $"\"{text}\"",
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
    };
}
