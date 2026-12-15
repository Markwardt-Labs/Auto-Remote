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
    /// Gets the capability and effort chosen for running it, or an empty text when both are left to the workspace.
    /// </summary>
    public string Run => MessageParts.Parse(Input.Text).Run.Label;

    /// <summary>
    /// Gets a value indicating whether a capability or effort was chosen for running it.
    /// </summary>
    public bool HasRun => Run.Length > 0;

    /// <summary>
    /// Gets how the input is repeated once it runs, or that it is the next run of the loop that runs, or an empty text when it is sent once.
    /// </summary>
    public string Repeat => Input.Repeat is not { } repeat ? string.Empty : string.Join(" · ", new[] { Input.IsLoop ? "Next run of the loop" : "Repeats", Ends(repeat) }.OfType<string>());

    /// <summary>
    /// Gets a value indicating whether the input is repeated.
    /// </summary>
    public bool IsRepeated => Input.Repeat is not null;

    /// <summary>
    /// Gets a value indicating whether there is anything to say about why it waits.
    /// </summary>
    public bool HasDetail => Detail.Length > 0;

    // What ends the loop by itself, or null when nothing does.
    private string? Ends(LoopSettings repeat) => repeat.Condition switch
    {
        LoopCondition.UntilTime when repeat.Until is { } until => $"until {until.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)}",
        LoopCondition.ForDuration when repeat.DurationSeconds is { } seconds => Length(seconds),
        LoopCondition.Runs when repeat.Runs is { } runs => $"{runs} {(runs == 1 ? "run" : "runs")}",
        LoopCondition.UntilWindow => $"until {repeat.Window} {repeat.Percent:0.#}%",
        _ => null
    };

    private string Length(int seconds) => string.Join(' ', new[]
    {
        seconds >= 3600 ? $"{seconds / 3600} h" : null,
        seconds % 3600 >= 60 ? $"{seconds % 3600 / 60} min" : null
    }.OfType<string>());
}
