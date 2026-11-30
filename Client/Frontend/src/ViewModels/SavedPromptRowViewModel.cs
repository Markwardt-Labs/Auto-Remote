namespace Markwardt.AutoRemote.Client;

/// <summary>
/// One saved prompt as it is edited in settings: a row that opens to its name, its text and the button that deletes it, which asks first.
/// </summary>
internal sealed class SavedPromptRowViewModel : ViewModelBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SavedPromptRowViewModel" /> class.
    /// </summary>
    /// <param name="prompt">The prompt as it is, with the empty identifier for a new one.</param>
    /// <param name="edited">Told when the name or the text changes.</param>
    /// <param name="remove">Takes the row out of its list.</param>
    public SavedPromptRowViewModel(SavedPrompt prompt, Action edited, Action<SavedPromptRowViewModel> remove)
    {
        Id = prompt.Id;
        name = prompt.Name;
        text = prompt.Prompt;
        this.edited = edited;
        ToggleCommand = new AsyncCommand(_ =>
        {
            IsExpanded = !IsExpanded;
            return Task.CompletedTask;
        });
        AskDeleteCommand = new AsyncCommand(_ =>
        {
            // Nothing is lost with a row nothing was typed in.
            if (IsBlank)
            {
                remove(this);
            }
            else
            {
                IsConfirmingDelete = true;
            }

            return Task.CompletedTask;
        });
        CancelDeleteCommand = new AsyncCommand(_ =>
        {
            IsConfirmingDelete = false;
            return Task.CompletedTask;
        });
        DeleteCommand = new AsyncCommand(_ =>
        {
            remove(this);
            return Task.CompletedTask;
        });
    }

    private readonly Action edited;

    private string name;

    private string text;

    private bool isExpanded;

    private bool isConfirmingDelete;

    /// <summary>
    /// Gets the identifier of the prompt, empty for a new one until the server has given it one.
    /// </summary>
    public Guid Id { get; }

    /// <summary>
    /// Gets or sets what the prompt is listed as.
    /// </summary>
    public string Name
    {
        get => name;
        set
        {
            if (Set(ref name, value ?? string.Empty))
            {
                Raise(nameof(Title));
                edited();
            }
        }
    }

    /// <summary>
    /// Gets or sets what is sent to the AI.
    /// </summary>
    public string Prompt
    {
        get => text;
        set
        {
            if (Set(ref text, value ?? string.Empty))
            {
                Raise(nameof(Preview));
                edited();
            }
        }
    }

    /// <summary>
    /// Gets what the row is headed by: the name, or "New Prompt" while it has none.
    /// </summary>
    public string Title => string.IsNullOrWhiteSpace(name) ? "New Prompt" : name.Trim();

    /// <summary>
    /// Gets the text on one line, which shows under the name.
    /// </summary>
    public string Preview => text.ReplaceLineEndings(" ").Trim();

    /// <summary>
    /// Gets or sets a value indicating whether the row is open.
    /// </summary>
    public bool IsExpanded
    {
        get => isExpanded;
        set
        {
            if (Set(ref isExpanded, value) && !value)
            {
                IsConfirmingDelete = false;
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether the row asks to confirm that its prompt is to be deleted.
    /// </summary>
    public bool IsConfirmingDelete
    {
        get => isConfirmingDelete;
        private set => Set(ref isConfirmingDelete, value);
    }

    /// <summary>
    /// Gets a value indicating whether neither a name nor a text was given, which makes the row nothing to keep.
    /// </summary>
    public bool IsBlank => string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(text);

    /// <summary>
    /// Gets the command that opens or closes the row.
    /// </summary>
    public AsyncCommand ToggleCommand { get; }

    /// <summary>
    /// Gets the command of the delete button, which asks to confirm, except for a blank row, which it removes.
    /// </summary>
    public AsyncCommand AskDeleteCommand { get; }

    /// <summary>
    /// Gets the command that keeps the prompt after all.
    /// </summary>
    public AsyncCommand CancelDeleteCommand { get; }

    /// <summary>
    /// Gets the command that removes the prompt, which counts once the settings are saved.
    /// </summary>
    public AsyncCommand DeleteCommand { get; }

    /// <summary>
    /// Makes the prompt as it is sent to the server, trimmed as the server keeps it.
    /// </summary>
    /// <returns>The prompt.</returns>
    public SavedPrompt Build() => new() { Id = Id, Name = name.ReplaceLineEndings(" ").Trim(), Prompt = text.Trim() };
}
