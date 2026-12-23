namespace Markwardt.AutoRemote.Client;

/// <summary>
/// A row of a resources section: what a workspace, a session or the server takes. It is kept from one read to the next, so that what is on screen changes in place.
/// </summary>
internal sealed class ResourceRow : ViewModelBase
{
    private string state = string.Empty;

    private string summary = string.Empty;

    private bool isExpanded;

    private IReadOnlyList<ResourceProcessLine> processes = [];

    /// <summary>
    /// Gets what tells the row apart from the others, the same from one read to the next.
    /// </summary>
    public required string Key { get; init; }

    /// <summary>
    /// Gets what the row is about.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Gets or sets what it is doing, empty when the row does not say.
    /// </summary>
    public string State
    {
        get => state;
        set
        {
            if (Set(ref state, value))
            {
                Raise(nameof(HasState));
            }
        }
    }

    /// <summary>
    /// Gets or sets what it takes.
    /// </summary>
    public required string Summary
    {
        get => summary;
        set => Set(ref summary, value);
    }

    /// <summary>
    /// Gets a value indicating whether the row is a part of the workspace above it.
    /// </summary>
    public bool IsPart { get; init; }

    /// <summary>
    /// Gets a value indicating whether the row has details that expanding it shows.
    /// </summary>
    public bool CanExpand { get; init; }

    /// <summary>
    /// Gets or sets a value indicating whether the details of the row show.
    /// </summary>
    public bool IsExpanded
    {
        get => isExpanded;
        set => Set(ref isExpanded, value);
    }

    /// <summary>
    /// Gets or sets the processes that take the most memory or processor, none when the row does not list them.
    /// </summary>
    public IReadOnlyList<ResourceProcessLine> Processes
    {
        get => processes;
        set
        {
            if (!processes.SequenceEqual(value))
            {
                processes = value;
                Raise(nameof(Processes));
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether <see cref="State" /> says anything.
    /// </summary>
    public bool HasState => State.Length > 0;

    /// <summary>
    /// Gets the space left of the row.
    /// </summary>
    public Thickness Indent => new(IsPart ? 16 : 0, 0, 0, 0);

    /// <summary>
    /// Takes over what a later read says of the same row.
    /// </summary>
    /// <param name="read">The row as it was read later.</param>
    public void Take(ResourceRow read)
    {
        State = read.State;
        Summary = read.Summary;
        IsExpanded = read.IsExpanded;
        Processes = read.Processes;
    }
}
