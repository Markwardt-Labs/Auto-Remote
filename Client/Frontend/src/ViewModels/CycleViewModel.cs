namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The settings of a change cycle, as Send Options takes them and the editor of a cycle changes them.
/// </summary>
internal sealed class CycleViewModel : ViewModelBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="CycleViewModel" /> class.
    /// </summary>
    /// <param name="connection">The server connection.</param>
    /// <param name="workspace">The workspace.</param>
    public CycleViewModel(IServerConnection connection, WorkspaceInfo workspace) => Repeat = new LoopViewModel(connection, workspace, true);

    private decimal? minWorking;

    private decimal? maxWorking = 1;

    private decimal? minCompleted;

    private decimal? maxCompleted;

    private bool completes = true;

    private bool merges;

    /// <summary>
    /// Gets how long to wait between changes and what ends the cycle.
    /// </summary>
    public LoopViewModel Repeat { get; }

    /// <summary>
    /// Gets or sets how many changes are kept being worked on.
    /// </summary>
    public decimal? MinWorking
    {
        get => minWorking;
        set => Set(ref minWorking, value);
    }

    /// <summary>
    /// Gets or sets how many changes can be worked on at once.
    /// </summary>
    public decimal? MaxWorking
    {
        get => maxWorking;
        set => Set(ref maxWorking, value);
    }

    /// <summary>
    /// Gets or sets how many changes are kept complete.
    /// </summary>
    public decimal? MinCompleted
    {
        get => minCompleted;
        set => Set(ref minCompleted, value);
    }

    /// <summary>
    /// Gets or sets how many changes can wait complete.
    /// </summary>
    public decimal? MaxCompleted
    {
        get => maxCompleted;
        set => Set(ref maxCompleted, value);
    }

    /// <summary>
    /// Gets or sets a value indicating whether the changes are marked complete once their work is done.
    /// </summary>
    public bool AutoComplete
    {
        get => completes;
        set => Set(ref completes, value);
    }

    /// <summary>
    /// Gets or sets a value indicating whether the changes are merged once they are marked complete.
    /// </summary>
    public bool AutoMerge
    {
        get => merges;
        set => Set(ref merges, value);
    }

    /// <summary>
    /// Sets everything to what a new cycle starts with.
    /// </summary>
    /// <returns>A task that ends when the usage windows were read.</returns>
    public Task Prepare()
    {
        MinWorking = null;
        MaxWorking = 1;
        MinCompleted = null;
        MaxCompleted = null;
        AutoComplete = true;
        AutoMerge = false;
        return Repeat.Prepare();
    }

    /// <summary>
    /// Shows the settings of a cycle there is.
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <returns>A task that ends when the usage windows were read.</returns>
    public Task Load(CycleSettings settings)
    {
        MinWorking = settings.MinWorking > 0 ? settings.MinWorking : null;
        MaxWorking = settings.MaxWorking;
        MinCompleted = settings.MinCompleted > 0 ? settings.MinCompleted : null;
        MaxCompleted = settings.MaxCompleted;
        AutoComplete = settings.AutoComplete;
        AutoMerge = settings.AutoMerge;
        return Repeat.Load(settings.Repeat);
    }

    /// <summary>
    /// Makes the settings that are chosen.
    /// </summary>
    /// <param name="now">The current time.</param>
    /// <param name="prompt">What every change is started with.</param>
    /// <returns>The settings.</returns>
    /// <exception cref="InvalidOperationException">Something that is chosen cannot be.</exception>
    public CycleSettings Build(DateTimeOffset now, string prompt) => new()
    {
        Repeat = Repeat.Build(now, prompt),
        MinWorking = Count(minWorking) ?? 0,
        MaxWorking = Count(maxWorking),
        MinCompleted = Count(minCompleted) ?? 0,
        MaxCompleted = Count(maxCompleted),
        AutoComplete = completes,
        AutoMerge = merges
    };

    private int? Count(decimal? value) => value is null ? null : value >= 0 && value <= int.MaxValue ? (int)value.Value : throw new InvalidOperationException("The numbers of changes must be 0 or more.");
}
