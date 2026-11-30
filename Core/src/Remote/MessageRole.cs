namespace Markwardt.AutoRemote;

/// <summary>
/// The author of a <see cref="ChatMessage" />.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MessageRole
{
    /// <summary>
    /// The person using the client.
    /// </summary>
    User,

    /// <summary>
    /// Claude Code.
    /// </summary>
    Assistant
}
