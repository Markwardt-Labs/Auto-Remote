namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The tabs of a settings screen, of which one shows at a time.
/// </summary>
internal sealed class SettingsTabsViewModel : ViewModelBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SettingsTabsViewModel" /> class.
    /// </summary>
    /// <param name="first">The name of the tab that shows at first.</param>
    public SettingsTabsViewModel(string first)
    {
        selected = first;
        SelectCommand = new AsyncCommand(name =>
        {
            Selected = name as string ?? selected;
            return Task.CompletedTask;
        });
    }

    private string selected;

    /// <summary>
    /// Gets or sets the name of the tab that shows.
    /// </summary>
    public string Selected
    {
        get => selected;
        set => Set(ref selected, value);
    }

    /// <summary>
    /// Gets the command that shows the tab named by its parameter.
    /// </summary>
    public AsyncCommand SelectCommand { get; }
}
