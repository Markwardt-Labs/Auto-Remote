namespace Markwardt.AutoRemote.Server;

/// <summary>
/// A prepared prompt as it is kept on disk.
/// </summary>
internal sealed class StoredPrompt
{
    /// <summary>
    /// Gets the identifier.
    /// </summary>
    public required Guid Id { get; init; }

    /// <summary>
    /// Gets or sets the text.
    /// </summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets how many edits were made.
    /// </summary>
    public int Revision { get; set; }

    /// <summary>
    /// Gets a value indicating whether it was written with the report of the change, which lets the reporter edit it.
    /// </summary>
    public bool IsFirst { get; init; }

    /// <summary>
    /// Gets who may edit it, beyond those whose level or the change lets them.
    /// </summary>
    public HashSet<string> Editors { get; init; } = [];

    /// <summary>
    /// Gets who wrote in it.
    /// </summary>
    public HashSet<string> Contributors { get; init; } = [];

    /// <summary>
    /// Gets the files of the change that are sent to the AI with it.
    /// </summary>
    public HashSet<Guid> Files { get; init; } = [];

    /// <summary>
    /// Gets the latest edits, the newest last, on which an edit made on an older revision is restated.
    /// </summary>
    [JsonIgnore]
    public List<TextSplice> Recent { get; } = [];

    /// <summary>
    /// Gets or sets a value indicating whether it is being sent.
    /// </summary>
    [JsonIgnore]
    public bool IsSending { get; set; }
}
