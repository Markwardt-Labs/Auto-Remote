namespace Markwardt.AutoRemote.Client;

/// <summary>
/// What names one part of a prompt where the prompt itself is not shown.
/// </summary>
internal sealed record PromptLabel
{
    /// <summary>
    /// Gets what the part is called: the name of the saved prompt, or "Custom".
    /// </summary>
    public required string Title { get; init; }

    /// <summary>
    /// Gets everything the part sends, which the tooltip of the label shows.
    /// </summary>
    public required string Text { get; init; }

    /// <summary>
    /// Gets a value indicating whether the part sends something to show.
    /// </summary>
    public bool HasText => Text.Length > 0;
}
