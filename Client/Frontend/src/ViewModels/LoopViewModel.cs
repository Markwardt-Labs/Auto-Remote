namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The settings of a loop of the AI in a workspace, as Send Options takes them for Repeat and the editor of a running loop changes them: how often the prompt is sent and when the loop ends by itself. A change cycle repeats in the same way, with changes for runs.
/// </summary>
internal sealed class LoopViewModel : ViewModelBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="LoopViewModel" /> class.
    /// </summary>
    /// <param name="connection">The server connection.</param>
    /// <param name="workspace">The workspace.</param>
    /// <param name="forCycle">Whether these are the settings of a change cycle rather than of a loop.</param>
    public LoopViewModel(IServerConnection connection, WorkspaceInfo workspace, bool forCycle = false)
    {
        this.connection = connection;
        this.workspace = workspace;
        noun = forCycle ? "cycle" : "loop";
        unit = forCycle ? "change" : "run";
        CountLabel = forCycle ? "Changes" : "Runs";
        IntervalLabel = $"Minutes between {unit}s";
        All =
        [
            new(LoopCondition.Forever, "Until I cancel it"),
            new(LoopCondition.UntilTime, "Until a date and time"),
            new(LoopCondition.ForDuration, "For a length of time"),
            new(LoopCondition.Runs, $"For a number of {unit}s"),
            new(LoopCondition.UntilWindow, "Until a usage limit reaches a share")
        ];
        selectedCondition = All.First(choice => choice.Condition == LoopCondition.Forever);
    }

    private readonly IServerConnection connection;

    private readonly WorkspaceInfo workspace;

    private readonly string noun;

    private readonly string unit;

    private decimal? intervalMinutes = 15;

    private LoopConditionChoice selectedCondition;

    private DateTimeOffset? endDate;

    private TimeSpan? endTime;

    private decimal? hours = 2;

    private decimal? minutes = 0;

    private decimal? runs = 5;

    private IReadOnlyList<string> windows = [];

    private string? selectedWindow;

    private decimal? percent = 90;

    // The settings of the running loop that is edited, whose values stay exactly as they were while what shows for them is left alone.
    private LoopSettings? original;

    /// <summary>
    /// Gets the ways a loop can end by itself: the ones that need a usage window only when the AI service reports some.
    /// </summary>
    public IReadOnlyList<LoopConditionChoice> Conditions => [.. All.Where(choice => choice.Condition != LoopCondition.UntilWindow || windows.Count > 0)];

    /// <summary>
    /// Gets the usage windows the AI service reports, which a loop can watch.
    /// </summary>
    public IReadOnlyList<string> Windows => windows;

    /// <summary>
    /// Gets or sets the minutes from the start of one run to the start of the next; zero, or nothing (an empty box), runs again as soon as the last run is done.
    /// </summary>
    public decimal? IntervalMinutes
    {
        get => intervalMinutes;
        set => Set(ref intervalMinutes, value);
    }

    /// <summary>
    /// Gets or sets when the loop ends by itself.
    /// </summary>
    public LoopConditionChoice SelectedCondition
    {
        get => selectedCondition;
        set
        {
            if (value is not null && Set(ref selectedCondition, value))
            {
                Raise(nameof(IsUntilTime));
                Raise(nameof(IsDuration));
                Raise(nameof(IsRuns));
                Raise(nameof(IsWindow));
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether the loop ends at a date and time.
    /// </summary>
    public bool IsUntilTime => selectedCondition.Condition == LoopCondition.UntilTime;

    /// <summary>
    /// Gets a value indicating whether the loop ends after a length of time.
    /// </summary>
    public bool IsDuration => selectedCondition.Condition == LoopCondition.ForDuration;

    /// <summary>
    /// Gets a value indicating whether the loop ends after a number of runs.
    /// </summary>
    public bool IsRuns => selectedCondition.Condition == LoopCondition.Runs;

    /// <summary>
    /// Gets a value indicating whether the loop ends when a usage window reaches a share of its limit.
    /// </summary>
    public bool IsWindow => selectedCondition.Condition == LoopCondition.UntilWindow;

    /// <summary>
    /// Gets or sets the date the loop ends.
    /// </summary>
    public DateTimeOffset? EndDate
    {
        get => endDate;
        set => Set(ref endDate, value);
    }

    /// <summary>
    /// Gets or sets the time of that date the loop ends.
    /// </summary>
    public TimeSpan? EndTime
    {
        get => endTime;
        set => Set(ref endTime, value);
    }

    /// <summary>
    /// Gets or sets the hours part of the length of time the loop runs.
    /// </summary>
    public decimal? Hours
    {
        get => hours;
        set => Set(ref hours, value);
    }

    /// <summary>
    /// Gets or sets the minutes part of the length of time the loop runs.
    /// </summary>
    public decimal? Minutes
    {
        get => minutes;
        set => Set(ref minutes, value);
    }

    /// <summary>
    /// Gets what the time between runs, or between the changes of a cycle, is called.
    /// </summary>
    public string IntervalLabel { get; }

    /// <summary>
    /// Gets what the number that ends it counts.
    /// </summary>
    public string CountLabel { get; }

    /// <summary>
    /// Gets or sets how many runs the loop makes.
    /// </summary>
    public decimal? Runs
    {
        get => runs;
        set => Set(ref runs, value);
    }

    /// <summary>
    /// Gets or sets the usage window the loop watches.
    /// </summary>
    public string? SelectedWindow
    {
        get => selectedWindow;
        set => Set(ref selectedWindow, value);
    }

    /// <summary>
    /// Gets or sets the share of the window's limit, in percent, at which the loop ends.
    /// </summary>
    public decimal? Percent
    {
        get => percent;
        set => Set(ref percent, value);
    }

    private IReadOnlyList<LoopConditionChoice> All { get; }

    /// <summary>
    /// Puts the settings back to what they start from, and reads which usage windows the AI service reports so the loop can watch one.
    /// </summary>
    /// <returns>A task that completes once everything is read.</returns>
    public async Task Prepare()
    {
        original = null;
        IntervalMinutes = 15;
        ShowEnd(NextEvening(DateTimeOffset.Now));
        Hours = 2;
        Minutes = 0;
        Runs = 5;
        Percent = 90;
        IReadOnlyList<string> names = await ReadWindows();

        windows = names;
        selectedWindow = names.Contains(selectedWindow ?? string.Empty) ? selectedWindow : names.FirstOrDefault();

        SelectedCondition = All.First(choice => choice.Condition == LoopCondition.Forever);

        Raise(nameof(Conditions));
        Raise(nameof(Windows));
        Raise(nameof(SelectedWindow));
    }

    /// <summary>
    /// Shows the settings of a running loop so they can be changed, with what they start from for the other ways of ending, and reads which usage windows the AI service reports.
    /// </summary>
    /// <param name="settings">What the loop runs with.</param>
    /// <returns>A task that completes once everything is read. What the settings hold shows before that, and stays as it is changed meanwhile.</returns>
    public async Task Load(LoopSettings settings)
    {
        original = settings;
        IntervalMinutes = settings.IntervalSeconds / 60m;
        ShowEnd(settings.Until ?? NextEvening(DateTimeOffset.Now));
        Hours = settings.DurationSeconds is { } seconds ? seconds / 3600 : 2;
        Minutes = settings.DurationSeconds % 3600 / 60 ?? 0;
        Runs = settings.Runs ?? 5;
        Percent = (decimal?)settings.Percent ?? 90;
        ShowWindows(settings.Window is { } watched ? [watched] : [], settings.Window);
        SelectedCondition = All.First(choice => choice.Condition == settings.Condition);

        IReadOnlyList<string> names = await ReadWindows();

        // Another loop may be shown by now. The window the loop watches is offered even while the service does not report it.
        if (ReferenceEquals(original, settings))
        {
            ShowWindows(settings.Window is { } kept && !names.Contains(kept) ? [.. names, kept] : names, selectedWindow);
        }
    }

    private async Task<IReadOnlyList<string>> ReadWindows()
    {
        try
        {
            return [.. (await connection.GetUsage(workspace.Service, CancellationToken.None)).Windows.Select(window => window.Name)];
        }
        catch (Exception exception) when (exception is IOException or SocketException or RemoteException or ObjectDisposedException or InvalidDataException)
        {
            return [];
        }
    }

    private void ShowWindows(IReadOnlyList<string> names, string? selected)
    {
        string? chosen = selected is not null && names.Contains(selected) ? selected : names.FirstOrDefault();
        LoopConditionChoice condition = selectedCondition;
        windows = names;
        Raise(nameof(Conditions));
        Raise(nameof(Windows));
        // A list that is replaced can drop what was chosen from it, which is therefore said after.
        selectedWindow = chosen;
        selectedCondition = condition;
        Raise(nameof(SelectedWindow));
        Raise(nameof(SelectedCondition));
    }

    private DateTimeOffset NextEvening(DateTimeOffset now)
    {
        DateTime evening = now.LocalDateTime.Date.AddHours(23);
        return new DateTimeOffset(evening <= now.LocalDateTime ? evening.AddDays(1) : evening);
    }

    private void ShowEnd(DateTimeOffset end)
    {
        EndDate = new DateTimeOffset(end.ToLocalTime().Date);
        EndTime = TimeOfDay(end);
    }

    // A time of day as the time picker holds it, to the minute.
    private TimeSpan TimeOfDay(DateTimeOffset time) => new(time.ToLocalTime().Hour, time.ToLocalTime().Minute, 0);

    /// <summary>
    /// Builds the settings of the loop.
    /// </summary>
    /// <param name="now">The current time, which the end of the loop must be ahead of.</param>
    /// <param name="prompt">What every run sends.</param>
    /// <returns>The settings, which leave every run uncommitted.</returns>
    /// <exception cref="InvalidOperationException">What is chosen is not enough for a loop; the message says what is missing.</exception>
    public LoopSettings Build(DateTimeOffset now, string prompt)
    {
        if (prompt.Length == 0)
        {
            throw new InvalidOperationException($"There is nothing for the {noun} to send.");
        }

        decimal interval = intervalMinutes ?? 0;

        if (interval is < 0 or > 1440)
        {
            throw new InvalidOperationException($"The minutes between {unit}s must be between 0 and 1440.");
        }

        LoopSettings settings = new() { Prompt = prompt, IntervalSeconds = (int)Math.Round(interval * 60), Condition = selectedCondition.Condition };

        switch (selectedCondition.Condition)
        {
            case LoopCondition.UntilTime:
                if (endDate is not { } date || endTime is not { } time)
                {
                    throw new InvalidOperationException($"Choose the date and time the {noun} ends.");
                }

                DateTime chosen = date.Date + time;
                // An end that was not touched stays the same moment, seconds included.
                DateTimeOffset end = original is { Condition: LoopCondition.UntilTime, Until: { } kept } && chosen == kept.ToLocalTime().Date + TimeOfDay(kept) ? kept : new DateTimeOffset(chosen);

                if (end <= now)
                {
                    throw new InvalidOperationException("Choose a time ahead.");
                }

                return end - now > TimeSpan.FromDays(24) ? throw new InvalidOperationException($"The {noun} must end within the next 24 days.") : settings with { Until = end };
            case LoopCondition.ForDuration:
                // The boxes hold whole minutes, so a length left alone keeps the seconds they do not show.
                if (original is { Condition: LoopCondition.ForDuration, DurationSeconds: { } length } && hours == length / 3600 && minutes == length % 3600 / 60)
                {
                    return settings with { DurationSeconds = length };
                }

                int seconds = (int)(((hours ?? 0) * 3600) + ((minutes ?? 0) * 60));
                return seconds is > 0 and <= 24 * 86400 ? settings with { DurationSeconds = seconds } : throw new InvalidOperationException($"The {noun} must run for a time between a minute and 24 days.");
            case LoopCondition.Runs:
                return runs is >= 1 ? settings with { Runs = (int)runs.Value } : throw new InvalidOperationException($"The {noun} needs at least one {unit}.");
            case LoopCondition.UntilWindow:
                return selectedWindow is { } window && percent is >= 1 and <= 100 ? settings with { Window = window, Percent = (double)percent.Value } : throw new InvalidOperationException("Choose a usage window and a share between 1 and 100.");
            default:
                return settings;
        }
    }
}
