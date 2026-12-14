namespace Markwardt.AutoRemote;

/// <summary>
/// What a user chose about an input that is stored to run later, as a draft or in the queue.
/// </summary>
public sealed record InputOptions
{
    /// <summary>
    /// Gets the text.
    /// </summary>
    public required string Text { get; init; }

    /// <summary>
    /// Gets a value indicating whether the changes are committed after its work. One that is repeated says in <see cref="Repeat" /> whether that is after every run or once at the end.
    /// </summary>
    public bool AutoCommit { get; init; } = true;

    /// <summary>
    /// Gets the saved prompts and the user's own that <see cref="Text" /> is made of, or <see langword="null" /> when it is the user's own as a whole.
    /// </summary>
    public IReadOnlyList<PromptPart>? Parts { get; init; }

    /// <summary>
    /// Gets how it is repeated as a loop, or <see langword="null" /> when it is sent once. Its prompt, parts and whether it commits are those of the input, whatever it holds itself.
    /// </summary>
    public LoopSettings? Repeat { get; init; }
}
