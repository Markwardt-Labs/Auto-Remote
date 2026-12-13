namespace Markwardt.AutoRemote.Client;

/// <summary>
/// A queued input or a draft as the list of stored inputs shows it.
/// </summary>
/// <param name="Input">The stored input.</param>
/// <param name="Detail">For a queued input, why it waits and when it is due, or an empty text.</param>
/// <param name="Place">For a queued input, where it stands in the queue, or <see langword="null" /> for a draft.</param>
internal sealed record StoredInputRowViewModel(SavedInput Input, string Detail = "", QueuePlaceViewModel? Place = null)
{
    /// <summary>
    /// Gets the name of the guest who queued it, or <see langword="null" />.
    /// </summary>
    public string? Sender => Input.Sender?.Name;

    /// <summary>
    /// Gets a value indicating whether a guest queued it.
    /// </summary>
    public bool HasSender => Input.Sender is not null;

    /// <summary>
    /// Gets the text of the input without the lines that name its attached files.
    /// </summary>
    public string Text => MessageParts.Parse(Input.Text).Body;

    /// <summary>
    /// Gets a value indicating whether there is any text to show.
    /// </summary>
    public bool HasText => Text.Length > 0;

    /// <summary>
    /// Gets the names of the attached files, in one line.
    /// </summary>
    public string Attachments => string.Join(", ", MessageParts.Parse(Input.Text).Files.Select(file => file.Name));

    /// <summary>
    /// Gets a value indicating whether files are attached to the input.
    /// </summary>
    public bool HasAttachments => Attachments.Length > 0;

    /// <summary>
    /// Gets a value indicating whether there is anything to say about why it waits.
    /// </summary>
    public bool HasDetail => Detail.Length > 0;
}
