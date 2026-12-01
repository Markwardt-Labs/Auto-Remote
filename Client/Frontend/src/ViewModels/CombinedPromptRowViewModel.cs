namespace Markwardt.AutoRemote.Client;

/// <summary>
/// One saved prompt in the listing that combines prompts, which can be chosen with others.
/// </summary>
/// <param name="prompt">The prompt.</param>
/// <param name="isSelected">Whether it is chosen already.</param>
/// <param name="changed">Told when it is chosen or no longer is.</param>
internal sealed class CombinedPromptRowViewModel(SavedPrompt prompt, bool isSelected, Action<CombinedPromptRowViewModel> changed) : ViewModelBase
{
    private bool isSelected = isSelected;

    /// <summary>
    /// Gets the prompt.
    /// </summary>
    public SavedPrompt Source => prompt;

    /// <summary>
    /// Gets what the prompt is listed as.
    /// </summary>
    public string Name => prompt.Name;

    /// <summary>
    /// Gets or sets a value indicating whether the prompt is one of those combined.
    /// </summary>
    public bool IsSelected
    {
        get => isSelected;
        set
        {
            if (Set(ref isSelected, value))
            {
                changed(this);
            }
        }
    }
}
