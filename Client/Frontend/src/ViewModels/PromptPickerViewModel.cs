namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The list the saved prompts button of the message box pops up: the saved prompts the workspace offers, read anew each time it opens, so what was changed in the settings by any client is there. Choosing one submits it as the send button submits what is typed, and asking for its options opens Send Options for it.
/// </summary>
internal sealed class PromptPickerViewModel : ViewModelBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PromptPickerViewModel" /> class.
    /// </summary>
    /// <param name="connection">The server connection.</param>
    /// <param name="workspaceId">The workspace whose prompts are listed.</param>
    /// <param name="submit">Submits a chosen prompt.</param>
    /// <param name="options">Opens Send Options for a prompt.</param>
    public PromptPickerViewModel(IServerConnection connection, Guid workspaceId, Func<SavedPrompt, Task> submit, Func<SavedPrompt, Task> options)
    {
        this.connection = connection;
        this.workspaceId = workspaceId;
        LoadCommand = new AsyncCommand(_ => Load(), null, false);
        ChooseCommand = new AsyncCommand(parameter => Pick(parameter, submit), null, false);
        OptionsCommand = new AsyncCommand(parameter => Pick(parameter, options), null, false);
    }

    private readonly IServerConnection connection;

    private readonly Guid workspaceId;

    private int reads;

    private bool isReading;

    private bool isRead;

    /// <summary>
    /// Occurs when a prompt was chosen or its options were asked for, which closes the list.
    /// </summary>
    public event Action? Picked;

    /// <summary>
    /// Gets the prompts the workspace offers, in the order they are listed. While they are read again, those read before show.
    /// </summary>
    public ObservableCollection<SavedPrompt> Prompts { get; } = [];

    /// <summary>
    /// Gets a value indicating whether there is nothing to list yet because the first read is under way.
    /// </summary>
    public bool IsLoading => isReading && !isRead;

    /// <summary>
    /// Gets a value indicating whether the workspace offers no saved prompt.
    /// </summary>
    public bool HasNone => isRead && !HasError && Prompts.Count == 0;

    /// <summary>
    /// Gets the command that reads the prompts, run as the list opens.
    /// </summary>
    public AsyncCommand LoadCommand { get; }

    /// <summary>
    /// Gets the command that submits the prompt given as its parameter.
    /// </summary>
    public AsyncCommand ChooseCommand { get; }

    /// <summary>
    /// Gets the command that opens Send Options for the prompt given as its parameter.
    /// </summary>
    public AsyncCommand OptionsCommand { get; }

    /// <summary>
    /// Reads the prompts the workspace offers; a failure shows in <see cref="ViewModelBase.Error" />, and only the latest read counts.
    /// </summary>
    /// <returns>A task that completes once the read has finished.</returns>
    public async Task Load()
    {
        int mine = ++reads;
        Error = null;
        isReading = true;
        RaiseState();
        IReadOnlyList<SavedPrompt>? read = null;
        string? problem = null;

        try
        {
            read = await connection.GetSavedPrompts(workspaceId, CancellationToken.None);
        }
        catch (Exception exception) when (exception is IOException or SocketException or RemoteException or UnauthorizedAccessException or InvalidDataException or ObjectDisposedException)
        {
            problem = $"The saved prompts could not be read: {exception.Message}";
        }

        if (mine != reads)
        {
            return;
        }

        // What can no longer be told to be offered is not left to be chosen.
        if (read is null || !read.SequenceEqual(Prompts))
        {
            Prompts.Clear();

            foreach (SavedPrompt prompt in read ?? [])
            {
                Prompts.Add(prompt);
            }
        }

        isRead = read is not null;
        isReading = false;
        Error = problem;
        RaiseState();
    }

    private Task Pick(object? parameter, Func<SavedPrompt, Task> action)
    {
        if (parameter is not SavedPrompt prompt)
        {
            return Task.CompletedTask;
        }

        Picked?.Invoke();
        return action(prompt);
    }

    private void RaiseState()
    {
        Raise(nameof(IsLoading));
        Raise(nameof(HasNone));
    }
}
