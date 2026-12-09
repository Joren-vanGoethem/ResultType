using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using JV.ResultUtilities.ValidationMessage;

namespace JV.ResultUtilities.Exceptions;


/// <summary>
/// Carries a failed result's <see cref="ValidationMessages"/> through an exception. The message is each
/// message's <see cref="ValidationMessage.ValidationMessage.MapToErrorMessage"/> joined with <c>"; "</c>, so a
/// parameter the key marks sensitive shows as <see cref="ValidationParameter.RedactedValue"/> wherever the
/// exception is logged.
/// </summary>
[Serializable]
public sealed class ResultException : Exception
{
  private static readonly IReadOnlyDictionary<string, object?> NoExtensions =
    new ReadOnlyDictionary<string, object?>(new Dictionary<string, object?>());

  /// <summary>
  /// The names an <see cref="Extensions"/> entry cannot take, compared case-insensitively: the members of the
  /// problem body the ASP.NET Core package writes itself (<c>type</c>, <c>title</c>, <c>status</c>,
  /// <c>detail</c>, <c>instance</c>, <c>traceId</c>, <c>requestId</c>, <c>errors</c>, <c>validation</c>,
  /// <c>code</c>). An extension under one of them would replace or shadow that member.
  /// </summary>
  public static IReadOnlyCollection<string> ReservedExtensionNames { get; } = new HashSet<string>(
    ["type", "title", "status", "detail", "instance", "traceId", "requestId", "errors", "validation", "code"],
    StringComparer.OrdinalIgnoreCase);

  public IReadOnlyList<ValidationMessage.ValidationMessage> ValidationMessages { get; }

  /// <summary>
  /// The translation keys of <see cref="ValidationMessages"/>, in order, for log calls and tests that
  /// branch on which failure occurred without re-deriving it from the messages.
  /// </summary>
  public IReadOnlyList<string> Keys => ResultType.KeysOf(ValidationMessages);

  /// <summary>
  /// Extra members for the problem body, e.g. a readiness report next to a 503: the ASP.NET Core exception
  /// handler copies each entry into the body under its name. Empty unless the exception was created with
  /// extensions (<c>failure.ThrowIfFailure(new { readiness })</c>, <see cref="WithExtension"/>). Under Native
  /// AOT the app's own <c>JsonSerializerContext</c> must list each value's type.
  /// </summary>
  public IReadOnlyDictionary<string, object?> Extensions { get; }

  public ResultException(Result result)
    : base(string.Join("; ", result.ValidationMessages.Select(m => m.MapToErrorMessage())))
  {
    ValidationMessages = result.ValidationMessages;
    Extensions = NoExtensions;
  }

  public ResultException(ValidationMessage.ValidationMessage validationMessage)
    : base(validationMessage.MapToErrorMessage())
  {
    ValidationMessages = [validationMessage];
    Extensions = NoExtensions;
  }
  
  public ResultException(ValidationMessage.ValidationMessage[] validationMessages)
    : base(string.Join("; ", validationMessages.Select(m => m.MapToErrorMessage())))
  {
    ValidationMessages = validationMessages;
    Extensions = NoExtensions;
  }
  
  public ResultException(IList<ValidationMessage.ValidationMessage> validationMessages)
    : base(string.Join("; ", validationMessages.Select(m => m.MapToErrorMessage())))
  {
    ValidationMessages = validationMessages.ToArray();
    Extensions = NoExtensions;
  }
  
  public ResultException(IEnumerable<ValidationMessage.ValidationMessage> validationMessages)
    : this(validationMessages.ToArray())
  {
  }

  public ResultException(ValidationKeyDefinition validationKey)
    : base($"ValidationKey: {validationKey.TranslationKey}")
  {
    ValidationMessages = [ValidationMessage.ValidationMessage.Create(validationKey)];
    Extensions = NoExtensions;
  }

  /// <summary>
  /// Carries <paramref name="validationMessages"/> and the problem-body <paramref name="extensions"/>, copied.
  /// </summary>
  /// <exception cref="ArgumentException">An extension name is empty or whitespace, or one of <see cref="ReservedExtensionNames"/>.</exception>
  public ResultException(IEnumerable<ValidationMessage.ValidationMessage> validationMessages,
    IReadOnlyDictionary<string, object?> extensions)
    : this(validationMessages)
  {
    Extensions = CopyExtensions(NoExtensions, extensions);
  }

  // Keeps the Message of the exception it is copied from, whichever constructor built that one.
  private ResultException(ResultException source, IReadOnlyDictionary<string, object?> extensions)
    : base(source.Message)
  {
    ValidationMessages = source.ValidationMessages;
    Extensions = extensions;
  }

  /// <summary>
  /// A new exception with the same messages, <see cref="Exception.Message"/> and extensions, plus
  /// <paramref name="name"/> = <paramref name="value"/>, replacing an extension of that name:
  /// <c>throw failure.ToException().WithExtension("readiness", report);</c>. This exception is left unchanged.
  /// Call it before throwing; the new exception has no stack trace until it is thrown.
  /// </summary>
  /// <exception cref="ArgumentException"><paramref name="name"/> is empty or whitespace, or one of <see cref="ReservedExtensionNames"/>.</exception>
  public ResultException WithExtension(string name, object? value)
    => new(this, CopyExtensions(Extensions, new Dictionary<string, object?> { [ValidName(name)] = value }));

  /// <summary>
  /// A new exception with the same messages and <see cref="Exception.Message"/>, whose extensions are this
  /// exception's plus <paramref name="extensions"/>, each replacing an extension of the same name.
  /// </summary>
  /// <exception cref="ArgumentException">An extension name is empty or whitespace, or one of <see cref="ReservedExtensionNames"/>.</exception>
  public ResultException WithExtensions(IReadOnlyDictionary<string, object?> extensions)
    => new(this, CopyExtensions(Extensions, extensions));

  private static IReadOnlyDictionary<string, object?> CopyExtensions(
    IReadOnlyDictionary<string, object?> current, IReadOnlyDictionary<string, object?> added)
  {
    if (added == null) throw new ArgumentNullException(nameof(added), "Pass the extensions to add.");

    var merged = new Dictionary<string, object?>(current, StringComparer.Ordinal);
    foreach (var entry in added)
      merged[ValidName(entry.Key)] = entry.Value;

    return new ReadOnlyDictionary<string, object?>(merged);
  }

  private static string ValidName(string name)
  {
    if (string.IsNullOrWhiteSpace(name))
      throw new ArgumentException("An extension name cannot be null or whitespace.", nameof(name));
    if (ReservedExtensionNames.Contains(name))
      throw new ArgumentException(
        $"'{name}' is a member the problem body writes itself; choose another extension name. Reserved: {string.Join(", ", ReservedExtensionNames)}.",
        nameof(name));

    return name;
  }
}
