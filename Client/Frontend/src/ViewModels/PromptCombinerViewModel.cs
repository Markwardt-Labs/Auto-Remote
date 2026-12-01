namespace Markwardt.AutoRemote.Client;

/// <summary>
/// A listing from which any number of the saved prompts, and one of the user's own, are chosen to make a prompt of, in the order they are listed. It serves in two ways. Asking the saved prompts button for its options opens it to combine prompts, for which Send Options then opens; what was chosen and typed for that stays until the combination was taken, so leaving this or Send Options loses none of it. Editing what a prompt is made of, as Send Options and the editor of a loop do, opens it on those parts, which stay as they are while the editing is left.
/// </summary>
internal sealed class PromptCombinerViewModel : ViewModelBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PromptCombinerViewModel" /> class.
    /// </summary>
    /// <param name="picker">Reads the prompts the workspace offers.</param>
    /// <param name="isOffered">Tells whether prompts can be combined in the workspace.</param>
    /// <param name="options">Opens Send Options for the parts of a combined prompt, for a listing that combines prompts.</param>
    public PromptCombinerViewModel(PromptPickerViewModel picker, Func<bool> isOffered, Func<IReadOnlyList<PromptPart>, Task>? options = null)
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

    private readonly Func<IReadOnlyList<PromptPart>, Task>? options;

    // Kept apart from the rows, which are made anew when the prompts changed and are gone while they cannot be read.
    private readonly HashSet<Guid> selected = [];

    // The saved prompts of the prompt that is edited, which are listed as it has them, also one that is no longer offered.
    private readonly List<SavedPrompt> held = [];

    // Takes the parts of the prompt that is edited, or null while prompts are combined.
    private Action<IReadOnlyList<PromptPart>>? apply;

    // Whether a prompt of the user's own counts without any text, as one does that stands for attached files too.
    private bool keepsBlankCustom;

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
    /// Gets what the listing is headed by.
    /// </summary>
    public string Title => apply is null ? "Combine Prompts" : "Edit Prompt";

    /// <summary>
    /// Gets what the button that goes ahead says.
    /// </summary>
    public string ConfirmText => apply is null ? "Continue" : "Done";

    /// <summary>
    /// Gets or sets a value indicating whether the listing is showing.
    /// </summary>
    public bool IsOpen
    {
        get => isOpen;
        set => Set(ref isOpen, value);
    }

    /// <summary>
    /// Gets or sets a value indicating whether a prompt of the user's own is one of those chosen, after the saved ones.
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
    /// Gets the command that closes the listing and takes what is chosen, once something is.
    /// </summary>
    public AsyncCommand ConfirmCommand { get; }

    /// <summary>
    /// Gets the command that closes the listing.
    /// </summary>
    public AsyncCommand CancelCommand { get; }

    /// <summary>
    /// Opens the listing to combine prompts, which shows the prompts read before while they are read again.
    /// </summary>
    /// <returns>A task that completes once the prompts are read.</returns>
    public Task Open() => Show();

    /// <summary>
    /// Opens the listing on what a prompt is made of, so parts can be added and removed. A saved prompt that is already a part keeps the text it has there, also when it was changed or deleted since.
    /// </summary>
    /// <param name="parts">The parts of the prompt, which are chosen.</param>
    /// <param name="custom">What the box for a prompt of the user's own holds, also while it is not one of the parts.</param>
    /// <param name="keepsBlank">Whether a prompt of the user's own counts without any text.</param>
    /// <param name="edited">Takes the parts once they are confirmed.</param>
    /// <returns>A task that completes once the prompts are read.</returns>
    public Task Edit(IReadOnlyList<PromptPart> parts, string custom, bool keepsBlank, Action<IReadOnlyList<PromptPart>> edited)
    {
        apply = edited;
        keepsBlankCustom = keepsBlank;
        held.Clear();
        held.AddRange(parts.Where(part => !part.IsCustom).Select(part => new SavedPrompt { Id = part.SavedPromptId!.Value, Name = part.Title, Prompt = part.Text }));
        Choose(parts);
        CustomPrompt = custom;
        // The rows hold what was chosen for what was listed before.
        Rows.Clear();
        Raise(nameof(Title));
        Raise(nameof(ConfirmText));
        return Show();
    }

    /// <summary>
    /// Takes the parts the combination came to be made of where it was edited, so it is offered like that again.
    /// </summary>
    /// <param name="parts">The parts.</param>
    public void Keep(IReadOnlyList<PromptPart> parts)
    {
        Choose(parts);

        if (parts.FirstOrDefault(part => part.IsCustom) is { } own)
        {
            CustomPrompt = own.Text;
        }
    }

    /// <summary>
    /// Takes note that a combination was taken, which is then not offered again, unless something else was chosen meanwhile.
    /// </summary>
    /// <param name="taken">The parts that were taken.</param>
    public void Forget(IReadOnlyList<PromptPart> taken)
    {
        // A saved prompt is the same one whatever its text; one of the user's own is its text.
        IEnumerable<(Guid?, string)> Chosen(IReadOnlyList<PromptPart> parts) => parts.Select(part => (part.SavedPromptId, part.IsCustom ? part.Text : string.Empty));

        if (Combine() is not { } chosen || !Chosen(chosen).SequenceEqual(Chosen(taken)))
        {
            return;
        }

        Choose([]);
        CustomPrompt = string.Empty;
    }

    private void Choose(IReadOnlyList<PromptPart> parts)
    {
        selected.Clear();
        selected.UnionWith(parts.Select(part => part.SavedPromptId).OfType<Guid>());
        IsCustomSelected = parts.Any(part => part.IsCustom);

        foreach (CombinedPromptRowViewModel row in Rows)
        {
            row.IsSelected = parts.Any(part => part.SavedPromptId == row.Source.Id);
        }

        ConfirmCommand.Refresh();
    }

    private async Task Show()
    {
        ShowRows();
        IsOpen = true;
        await Picker.Load();
        ShowRows();
    }

    private void ShowRows()
    {
        List<SavedPrompt> listed =
        [
            .. Picker.Prompts.Select(offered => held.FirstOrDefault(prompt => prompt.Id == offered.Id) ?? offered),
            .. held.Where(prompt => Picker.Prompts.All(offered => offered.Id != prompt.Id))
        ];

        if (!Rows.Select(row => row.Source).SequenceEqual(listed))
        {
            Rows.Clear();

            foreach (SavedPrompt prompt in listed)
            {
                Rows.Add(new CombinedPromptRowViewModel(prompt, selected.Contains(prompt.Id), Chosen));
            }
        }

        ConfirmCommand.Refresh();
    }

    private void Chosen(CombinedPromptRowViewModel row)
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

    // The parts that are chosen, or null while nothing is.
    private IReadOnlyList<PromptPart>? Combine()
    {
        List<PromptPart> parts = [.. Rows.Where(row => row.IsSelected).Select(row => PromptPart.From(row.Source))];

        if (isCustomSelected && (keepsBlankCustom || !string.IsNullOrWhiteSpace(customPrompt)))
        {
            parts.Add(new PromptPart { Text = customPrompt.Trim() });
        }

        return parts.Count == 0 ? null : parts;
    }

    private Task Confirm()
    {
        if (!isOpen || Combine() is not { } chosen)
        {
            return Task.CompletedTask;
        }

        IsOpen = false;

        if (apply is { } edited)
        {
            edited(chosen);
            return Task.CompletedTask;
        }

        return options?.Invoke(chosen) ?? Task.CompletedTask;
    }
}
