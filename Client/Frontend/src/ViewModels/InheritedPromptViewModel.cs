namespace Markwardt.AutoRemote.Client;

/// <summary>
/// A saved prompt of the global settings as a workspace's settings show it: the workspace offers it unless it is turned off here.
/// </summary>
internal sealed class InheritedPromptViewModel : ViewModelBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="InheritedPromptViewModel" /> class.
    /// </summary>
    /// <param name="prompt">The prompt of the global settings.</param>
    /// <param name="isOn">Whether the workspace offers it.</param>
    /// <param name="changed">Told when it is turned on or off.</param>
    public InheritedPromptViewModel(SavedPrompt prompt, bool isOn, Action<Guid, bool> changed)
    {
        Source = prompt;
        this.isOn = isOn;
        this.changed = changed;
    }

    private readonly Action<Guid, bool> changed;

    private bool isOn;

    /// <summary>
    /// Gets the prompt.
    /// </summary>
    public SavedPrompt Source { get; }

    /// <summary>
    /// Gets what the prompt is listed as.
    /// </summary>
    public string Name => Source.Name;

    /// <summary>
    /// Gets the text on one line, which shows under the name.
    /// </summary>
    public string Preview => Source.Prompt.ReplaceLineEndings(" ");

    /// <summary>
    /// Gets or sets a value indicating whether the workspace offers the prompt.
    /// </summary>
    public bool IsOn
    {
        get => isOn;
        set
        {
            if (Set(ref isOn, value))
            {
                changed(Source.Id, value);
            }
        }
    }
}
