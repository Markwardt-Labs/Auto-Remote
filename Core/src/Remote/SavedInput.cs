namespace Markwardt.AutoRemote;

/// <summary>
/// An input a user stored in a workspace, as a draft or in the queue, with what was chosen about how it runs. Every client of the server sees it.
/// </summary>
public sealed record SavedInput
{
    /// <summary>
    /// Gets the identifier the entry is taken by.
    /// </summary>
    public required Guid Id { get; init; }

    /// <summary>
    /// Gets the text that was in the chat input, empty while the entry is being converted from speech or when that failed.
    /// </summary>
    public required string Text { get; init; }

    /// <summary>
    /// Gets when the entry was saved, or the recording of the speech it is made from ended.
    /// </summary>
    public required DateTimeOffset Time { get; init; }

    /// <summary>
    /// Gets a value indicating whether the entry is a recording the server is still turning into text, which fills <see cref="Text" /> when done and makes it a saved input like any other. Omitted when <see langword="false" />.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsConverting { get; init; }

    /// <summary>
    /// Gets whether the changes are committed after the work the input starts, after every run of one that is repeated. On unless it was turned off.
    /// </summary>
    public bool AutoCommit { get; init; } = true;

    /// <summary>
    /// Gets the saved prompts and the user's own that <see cref="Text" /> is made of, or <see langword="null" /> when it is the user's own as a whole.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<PromptPart>? Parts { get; init; }

    /// <summary>
    /// Gets how the input is repeated as a loop once it runs, or <see langword="null" /> when it is sent once.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LoopSettings? Repeat { get; init; }

    /// <summary>
    /// Gets whether the input is queued: the server sends it, or starts its loop, by itself once the work of the workspace is over.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsQueued { get; init; }

    /// <summary>
    /// Gets a value indicating whether the entry is the next run of the loop that runs, which stands in the queue like any queued input: what is ahead of it is sent before that run, and what is behind it waits for the loop to end. Changing the entry changes the loop, and removing it cancels the loop. Omitted when <see langword="false" />.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsLoop { get; init; }

    /// <summary>
    /// Gets why a recording could not be turned into text, or <see langword="null" /> for every other entry. The entry only goes away when discarded.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Error { get; init; }

    /// <summary>
    /// Gets what an older release stored about a queued input it had paused; the server reads it once and writes it no more.
    /// </summary>
    [JsonPropertyName("isPaused")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? WasPaused { get; init; }

    /// <summary>
    /// Gets a value indicating whether the entry is a text that can be taken, which is every entry that is not a recording still being converted or one that failed to be.
    /// </summary>
    [JsonIgnore]
    public bool IsReady => !IsConverting && Error is null;

    /// <summary>
    /// Gets a value indicating whether the conversion of the entry from speech failed.
    /// </summary>
    [JsonIgnore]
    public bool HasError => Error is not null;

    /// <summary>
    /// Gets the guest who queued it, or <see langword="null" /> for the owner.
    /// </summary>
    public GitPerson? Sender { get; init; }
}
