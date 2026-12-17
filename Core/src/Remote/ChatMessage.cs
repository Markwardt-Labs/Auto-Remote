namespace Markwardt.AutoRemote;

/// <summary>
/// One turn of a workspace's conversation with Claude Code.
/// </summary>
public sealed record ChatMessage
{
    /// <summary>
    /// Gets who wrote the message.
    /// </summary>
    public required MessageRole Role { get; init; }

    /// <summary>
    /// Gets the message text.
    /// </summary>
    public required string Text { get; init; }

    /// <summary>
    /// Gets when the message was written, or <see langword="null" /> when the conversation tool did not store it.
    /// </summary>
    public DateTimeOffset? Time { get; init; }

    /// <summary>
    /// Gets a value indicating whether the message is work the AI did on the way, a tool call or its result, rather than something it said; clients only show it when the workspace is set to show the AI's work, and then dimmed.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsWork { get; init; }

    /// <summary>
    /// Gets a value indicating whether the message is the reasoning of the AI (always work too), which the server keeps like any message and streams while the AI reasons, so a client replaces the streamed text with it, in place, when the reasoning ends.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsThought { get; init; }

    /// <summary>
    /// Gets a value indicating whether the message notes an Auto Commit, whose commit message is its <see cref="Text" />. It is the server's own note, which the AI did not write, though its <see cref="Role" /> is <see cref="MessageRole.Assistant" />.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsCommit { get; init; }

    /// <summary>
    /// Gets a value indicating whether the message is a note of the server about what it did by itself, such as that it stopped a loop, whose <see cref="Text" /> is the note. The AI did not write it, though its <see cref="Role" /> is <see cref="MessageRole.Assistant" />.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsNotice { get; init; }

    /// <summary>
    /// Gets a value indicating whether it is a note that something was paused automatically; it is a notice too.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsAutoPause { get; init; }

    /// <summary>
    /// Gets a value indicating whether it is a note that something paused went on, or that the server sent work again; it is a notice too.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsAutoResume { get; init; }

    /// <summary>
    /// Gets a value indicating whether it is a note that the user paused the workspace; it is a notice too.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsPause { get; init; }

    /// <summary>
    /// Gets a value indicating whether it is a note that the user resumed what they paused; it is a notice too.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsResume { get; init; }

    /// <summary>
    /// Gets a value indicating whether the message is the answer to a question asked with Speculate, whose <see cref="Text" /> is the last thing the AI of the speculation said. The AI of this workspace did not write it, though its <see cref="Role" /> is <see cref="MessageRole.Assistant" />.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsResponse { get; init; }

    /// <summary>
    /// Gets the question a response answers, or <see langword="null" /> for any other message.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Question { get; init; }

    /// <summary>
    /// Gets a value indicating whether this is a prompt a client shows while it is on its way to the server, until the server's copy takes its place. It is the client's own and never sent.
    /// </summary>
    [JsonIgnore]
    public bool IsPending { get; init; }

    /// <summary>
    /// Gets the name of the guest who sent it, or <see langword="null" /> for the owner's and everything else.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Sender { get; init; }
}
