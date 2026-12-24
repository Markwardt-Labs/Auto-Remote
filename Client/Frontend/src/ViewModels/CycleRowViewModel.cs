namespace Markwardt.AutoRemote.Client;

/// <summary>
/// A change cycle as the list in the main view of its workspace shows it.
/// </summary>
internal sealed record CycleRowViewModel
{
    /// <summary>
    /// Gets the cycle.
    /// </summary>
    public required ChangeCycle Cycle { get; init; }

    /// <summary>
    /// Gets what each change is started with.
    /// </summary>
    public string Prompt => PromptPart.Split(Cycle.Settings.Repeat.Prompt).Body;

    /// <summary>
    /// Gets how far the cycle is.
    /// </summary>
    public required string Status { get; init; }

    /// <summary>
    /// Gets why it starts nothing, when something keeps it from doing so.
    /// </summary>
    public string? Problem => Cycle.Error ?? Cycle.Holding;

    /// <summary>
    /// Gets a value indicating whether there is a problem to show.
    /// </summary>
    public bool HasProblem => Problem is not null;

    /// <summary>
    /// Gets the text of the button that pauses or resumes it.
    /// </summary>
    public string ToggleText => Cycle.IsPaused ? "Resume" : "Pause";
}
