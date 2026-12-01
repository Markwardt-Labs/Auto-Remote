namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The listing that asking the saved prompts button for its options opens: any number of the saved prompts, and one of the user's own, are chosen and combined into a single prompt, in the order they are listed, for which Send Options then opens. What was chosen and typed stays until the combination was taken, so leaving this or Send Options loses none of it.
/// </summary>
internal sealed class PromptCombinerViewModel : ViewModelBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PromptCombinerViewModel" /> class.
    /// </summary>
    /// <param name="picker">Reads the prompts the workspace offers.</param>
    /// <param name="isOffered">Tells whether prompts can be combined in the workspace.</param>
    /// <param name="options">Opens Send Options for the combined prompt, with what to run once it was taken.</param>
    public PromptCombinerViewModel(PromptPickerViewModel picker, Func<bool> isOffered, Func<SavedPrompt, Action, Task> options)
    {
        Picker = picker;
        this.options = options;
        OpenCommand = new AsyncCommand(_ => Open(), isOffered, false);
        ConfirmCommand = new AsyncCommand(_ => Confirm(), () => Combine() is not null, false);
        CancelCommand = new AsyncCommand(_ =>
        {
            IsOpen = false;
            return Task.CompletedTask;
        });
    }

    private readonly Func<SavedPrompt, Action, Task> options;

    private readonly string customName = "Custom";

    // Kept apart from the rows, which are made anew when the prompts changed and are gone while they cannot be read.
    private readonly HashSet<Guid> selected = [];

    private bool isOpen;

    private bool isCustomSelected;

    private string customPrompt = string.Empty;

    /// <summary>
    /// Gets what reads the prompts, which tells whether the first read is under way and why a read failed.
    /// </summary>
    public PromptPickerViewModel Picker { get; }

    /// <summary>
    /// Gets the saved prompts to choose from, in the order they are listed and combined in.
    /// </summary>
    public ObservableCollection<CombinedPromptRowViewModel> Rows { get; } = [];

    /// <summary>
    /// Gets or sets a value indicating whether the listing is showing.
    /// </summary>
    public bool IsOpen
    {
        get => isOpen;
        set => Set(ref isOpen, value);
    }

    /// <summary>
    /// Gets or sets a value indicating whether a prompt of the user's own is one of those combined, after the saved ones.
    /// </summary>
    public bool IsCustomSelected
    {
        get => isCustomSelected;
        set
        {
            if (Set(ref isCustomSelected, value))
            {
                ConfirmCommand.Refresh();
            }
        }
    }

    /// <summary>
    /// Gets or sets the prompt of the user's own.
    /// </summary>
    public string CustomPrompt
    {
        get => customPrompt;
        set
        {
            if (Set(ref customPrompt, value ?? string.Empty))
            {
                ConfirmCommand.Refresh();
            }
        }
    }

    /// <summary>
    /// Gets the command that opens the listing.
    /// </summary>
    public AsyncCommand OpenCommand { get; }

    /// <summary>
    /// Gets the command that closes the listing and opens Send Options for the combined prompt, once something is chosen.
    /// </summary>
    public AsyncCommand ConfirmCommand { get; }

    /// <summary>
    /// Gets the command that closes the listing.
    /// </summary>
    public AsyncCommand CancelCommand { get; }

    /// <summary>
    /// Opens the listing, which shows the prompts read before while they are read again.
    /// </summary>
    /// <returns>A task that completes once the prompts are read.</returns>
    public async Task Open()
    {
        ShowRows();
        IsOpen = true;
        await Picker.Load();
        ShowRows();
    }

    private void ShowRows()
    {
        if (!Rows.Select(row => row.Source).SequenceEqual(Picker.Prompts))
        {
            Rows.Clear();

            foreach (SavedPrompt prompt in Picker.Prompts)
            {
                Rows.Add(new CombinedPromptRowViewModel(prompt, selected.Contains(prompt.Id), Choose));
            }
        }

        ConfirmCommand.Refresh();
    }

    private void Choose(CombinedPromptRowViewModel row)
    {
        if (row.IsSelected)
        {
            selected.Add(row.Source.Id);
        }
        else
        {
            selected.Remove(row.Source.Id);
        }

        ConfirmCommand.Refresh();
    }

    // The chosen prompts as one, or null while nothing is chosen. It has no identifier, since it is not one that is saved.
    private SavedPrompt? Combine()
    {
        List<(string Name, string Text)> parts = [.. Rows.Where(row => row.IsSelected).Select(row => (row.Name, row.Source.Prompt))];

        if (isCustomSelected && !string.IsNullOrWhiteSpace(customPrompt))
        {
            parts.Add((customName, customPrompt.Trim()));
        }

        return parts.Count == 0 ? null : new SavedPrompt { Id = Guid.Empty, Name = string.Join(" + ", parts.Select(part => part.Name)), Prompt = string.Join("\n\n", parts.Select(part => part.Text)) };
    }

    private Task Confirm()
    {
        if (!isOpen || Combine() is not { } combined)
        {
            return Task.CompletedTask;
        }

        IsOpen = false;
        return options(combined, () => Forget(combined));
    }

    // What was taken is not offered again, unless something else was chosen meanwhile.
    private void Forget(SavedPrompt taken)
    {
        if (Combine()?.Prompt != taken.Prompt)
        {
            return;
        }

        foreach (CombinedPromptRowViewModel row in Rows)
        {
            row.IsSelected = false;
        }

        selected.Clear();
        IsCustomSelected = false;
        CustomPrompt = string.Empty;
    }
}
