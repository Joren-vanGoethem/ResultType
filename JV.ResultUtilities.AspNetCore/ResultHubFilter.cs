using JV.ResultUtilities.Exceptions;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;

namespace JV.ResultUtilities.AspNetCore;

// Inside JV.ResultUtilities.* the bare name resolves to the ValidationMessage *namespace*; an alias
// declared inside this namespace takes precedence and restores the type.
using ValidationMessage = JV.ResultUtilities.ValidationMessage.ValidationMessage;

/// <summary>
/// Turns a <see cref="ResultException"/> thrown by a hub method into a <see cref="HubException"/>, whose
/// message SignalR sends to the client. Without it the client receives SignalR's generic
/// <c>An unexpected error occurred invoking 'X' on the server.</c> The message is the translated messages
/// joined with <see cref="ResultProblemDetailsOptions.MessageSeparator"/>, the same text as the problem body's
/// <c>detail</c>; <see cref="ResultHubFilterOptions.ErrorFormat"/> adds keys or parameters. SignalR prefixes
/// it, so the client sees <c>An unexpected error occurred invoking 'X' on the server. HubException: …</c>.
/// <para>
/// Any other exception passes through untouched and keeps SignalR's generic message. Register the filter
/// with <see cref="ResultSignalRServerBuilderExtensions.AddResultHubFilter"/>. Only hub method invocations
/// are covered: a <see cref="ResultException"/> from <c>OnConnectedAsync</c> or from a streaming method's
/// enumeration is left to SignalR.
/// </para>
/// </summary>
public sealed class ResultHubFilter(
    IResultMessageTranslator translator,
    IOptions<ResultProblemDetailsOptions> problemOptions,
    IOptions<ResultHubFilterOptions> options) : IHubFilter
{
    public async ValueTask<object?> InvokeMethodAsync(
        HubInvocationContext invocationContext,
        Func<HubInvocationContext, ValueTask<object?>> next)
    {
        ArgumentNullException.ThrowIfNull(next);

        try
        {
            return await next(invocationContext);
        }
        catch (ResultException exception)
        {
            throw new HubException(Describe(exception.ValidationMessages), exception);
        }
    }

    private string Describe(IReadOnlyList<ValidationMessage> messages)
    {
        var format = options.Value.ErrorFormat;
        return string.Join(problemOptions.Value.MessageSeparator, messages.Select(m => Describe(m, format)));
    }

    private string Describe(ValidationMessage message, ResultHubErrorFormat format)
    {
        var text = ResultMessageText.TranslateOrKey(translator, message);
        var key = format switch
        {
            ResultHubErrorFormat.Message => null,
            ResultHubErrorFormat.KeyAndMessage => message.TranslationKey,
            ResultHubErrorFormat.KeyWithParametersAndMessage => ResultMessageText.KeyWithParameters(message),
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Unknown ResultHubErrorFormat."),
        };

        if (key is null)
            return text;

        // An untranslated message is its key; repeating it after the key adds nothing.
        return text == message.TranslationKey ? key : $"{key}: {text}";
    }
}
