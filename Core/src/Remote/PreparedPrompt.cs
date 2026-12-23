namespace Markwardt.AutoRemote;

/// <summary>
/// A prompt of a change that is being written and has not been sent. Everyone who sees the change sees it being written.
/// </summary>
public sealed record PreparedPrompt
{
    /// <summary>
    /// Gets the identifier of the prompt.
    /// </summary>
    public required Guid Id { get; init; }

    /// <summary>
    /// Gets the text as it stands.
    /// </summary>
    public required string Text { get; init; }

    /// <summary>
    /// Gets the number of edits made to the text, which an edit and a send name so the server knows what they were made on.
    /// </summary>
    public required int Revision { get; init; }

    /// <summary>
    /// Gets a value indicating whether whoever asked may edit the text.
    /// </summary>
    public bool CanEdit { get; init; }

    /// <summary>
    /// Gets the identifiers of the collaborators who may edit this prompt, told to those who may change that.
    /// </summary>
    public IReadOnlyList<string> Editors { get; init; } = [];

    /// <summary>
    /// Gets the files of the change that are sent to the AI with it.
    /// </summary>
    public IReadOnlyList<Guid> Files { get; init; } = [];
}
