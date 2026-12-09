namespace JV.ResultUtilities.AspNetCore;

/// <summary>What the message of the <c>HubException</c> <see cref="ResultHubFilter"/> throws contains, per failed message.</summary>
public enum ResultHubErrorFormat
{
    /// <summary>The translated message only: <c>User 3f2c… was not found.</c></summary>
    Message,

    /// <summary>The key, then the translated message: <c>User.NotFound: User 3f2c… was not found.</c></summary>
    KeyAndMessage,

    /// <summary>
    /// The key with its invariant-formatted parameters, then the translated message:
    /// <c>User.NotFound (3f2c…): User 3f2c… was not found.</c> Every parameter value reaches the client, except
    /// that a parameter the key marks sensitive shows as <c>***</c> in the key part.
    /// </summary>
    KeyWithParametersAndMessage,
}

/// <summary>Configures how <see cref="ResultHubFilter"/> turns a <c>ResultException</c> into a <c>HubException</c>.</summary>
public sealed class ResultHubFilterOptions
{
    /// <summary>
    /// What each failed message contributes to the <c>HubException</c> message. A message whose translation
    /// is the key itself contributes the key part only. Default <see cref="ResultHubErrorFormat.Message"/>: the
    /// translated text, the same text as the problem body's <c>detail</c>, and no raw parameter values.
    /// </summary>
    public ResultHubErrorFormat ErrorFormat { get; set; } = ResultHubErrorFormat.Message;
}
