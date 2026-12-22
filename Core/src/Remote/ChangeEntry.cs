namespace Markwardt.AutoRemote;

/// <summary>
/// A prompt or a reply of the AI in the work of a change.
/// </summary>
public sealed record ChangeEntry
{
    /// <summary>
    /// Gets who said it: <see cref="MessageRole.User" /> for a prompt.
    /// </summary>
    public required MessageRole Role { get; init; }

    /// <summary>
    /// Gets the text.
    /// </summary>
    public required string Text { get; init; }

    /// <summary>
    /// Gets when it was said.
    /// </summary>
    public DateTimeOffset? Time { get; init; }

    /// <summary>
    /// Gets the name of who sent a prompt.
    /// </summary>
    public string? Sender { get; init; }

    /// <summary>
    /// Gets a value indicating whether the prompt still waits for the AI.
    /// </summary>
    public bool IsQueued { get; init; }

    /// <summary>
    /// Gets the identifier of the queued input of a waiting prompt, by which it is removed.
    /// </summary>
    public Guid? InputId { get; init; }
}
