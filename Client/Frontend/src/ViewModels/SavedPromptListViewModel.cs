namespace Markwardt.AutoRemote.Client;

/// <summary>
/// A list of saved prompts as it is edited in settings, those of the global settings or a workspace's own. The edits are sent with the rest of the settings; nothing can be added before the list was read, since what was added would replace it.
/// </summary>
internal sealed class SavedPromptListViewModel : ViewModelBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SavedPromptListViewModel" /> class.
    /// </summary>
    public SavedPromptListViewModel() => AddCommand = new AsyncCommand(_ => Add(), () => isShown);

    private bool isShown;

    /// <summary>
    /// Occurs when what <see cref="Build" /> makes may have changed by an edit.
    /// </summary>
    public event Action? Edited;

    /// <summary>
    /// Gets the rows, in the order the prompts are listed.
    /// </summary>
    public ObservableCollection<SavedPromptRowViewModel> Rows { get; } = [];

    /// <summary>
    /// Gets a value indicating whether the list was read and has no prompt.
    /// </summary>
    public bool HasNone => isShown && Rows.Count == 0;

    /// <summary>
    /// Gets the command that adds a new prompt at the end, open to be filled in.
    /// </summary>
    public AsyncCommand AddCommand { get; }

    /// <summary>
    /// Shows the prompts as the server has them. Rows that hold the same already stay as they are, open or with a row yet to be filled in.
    /// </summary>
    /// <param name="prompts">The prompts.</param>
    public void Show(IReadOnlyList<SavedPrompt> prompts)
    {
        if (isShown && Build().SequenceEqual(prompts))
        {
            return;
        }

        Rows.Clear();

        foreach (SavedPrompt prompt in prompts)
        {
            Rows.Add(Row(prompt));
        }

        isShown = true;
        AddCommand.Refresh();
        Raise(nameof(HasNone));
    }

    /// <summary>
    /// Makes the list as it is sent to the server, without rows nothing was typed in.
    /// </summary>
    /// <returns>The prompts.</returns>
    public IReadOnlyList<SavedPrompt> Build() => [.. Rows.Where(row => !row.IsBlank).Select(row => row.Build())];

    private SavedPromptRowViewModel Row(SavedPrompt prompt) => new(prompt, () => Edited?.Invoke(), Remove);

    private Task Add()
    {
        SavedPromptRowViewModel row = Row(new SavedPrompt { Id = Guid.Empty, Name = string.Empty, Prompt = string.Empty });
        row.IsExpanded = true;
        Rows.Add(row);
        Raise(nameof(HasNone));
        return Task.CompletedTask;
    }

    private void Remove(SavedPromptRowViewModel row)
    {
        if (Rows.Remove(row))
        {
            Raise(nameof(HasNone));
            Edited?.Invoke();
        }
    }
}
