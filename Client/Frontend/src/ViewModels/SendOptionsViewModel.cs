namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The Send Options panel of a workspace: what is submitted (what is in the message box, a saved prompt or a combination of prompts, or a stored input, as what it is opened from says, with parts that can then be added and removed), what is done with it (sent, queued, kept as a draft, or forked into a new session), whether it is repeated and what happens once it is done.
/// </summary>
internal sealed class SendOptionsViewModel : ViewModelBase, IAttaching
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SendOptionsViewModel" /> class.
    /// </summary>
    /// <param name="connection">The server connection.</param>
    /// <param name="workspace">The workspace whose chat is on screen.</param>
    /// <param name="chat">Its chat, whose message box holds what is sent.</param>
    /// <param name="git">Its git state, since what is about commits only shows for a repository.</param>
    /// <param name="isLooping">Tells whether a loop runs in the workspace, which rules out starting another.</param>
    /// <param name="editor">The listing that edits what is submitted.</param>
    public SendOptionsViewModel(IServerConnection connection, WorkspaceInfo workspace, ChatViewModel chat, GitViewModel git, Func<bool> isLooping, PromptCombinerViewModel editor)
    {
        this.connection = connection;
        this.workspace = workspace;
        this.chat = chat;
        this.git = git;
        this.isLooping = isLooping;
        this.editor = editor;
        Loop = new LoopViewModel(connection, workspace);
        ConfirmCommand = new AsyncCommand(_ => Confirm(), CanConfirm);
        CancelCommand = new AsyncCommand(_ =>
        {
            IsOpen = false;
            return Task.CompletedTask;
        });
        EditPromptCommand = new AsyncCommand(_ => EditPrompt(), null, false);
        RemoveFileCommand = new AsyncCommand(parameter =>
        {
            if (parameter is ChatAttachment file)
            {
                Files.Remove(file);
            }

            return Task.CompletedTask;
        }, null, false);
        // The panel follows what the message box holds while it is open; what is typed otherwise is none of its concern.
        chat.Attachments.CollectionChanged += (_, _) => FilesChanged();
        ownFiles.CollectionChanged += (_, _) => FilesChanged();
        chat.SendCommand.CanExecuteChanged += (_, _) => ConfirmCommand.Refresh();
        chat.QueueCommand.CanExecuteChanged += (_, _) => ConfirmCommand.Refresh();
        chat.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ChatViewModel.Input) && isOpen)
            {
                ShowLabels();
                ConfirmCommand.Refresh();
            }

            if (args.PropertyName is nameof(ChatViewModel.HasContent) or nameof(ChatViewModel.HasAttachments) or nameof(ChatViewModel.BlockReason) or nameof(ChatViewModel.IsAiWorking) or nameof(ChatViewModel.IsAutoCommitOn) or nameof(ChatViewModel.IsCommitting))
            {
                RaiseModes();
            }
        };
        git.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(GitViewModel.IsRepo))
            {
                RaiseModes();
            }
        };
    }

    private readonly IServerConnection connection;

    private readonly WorkspaceInfo workspace;

    private readonly ChatViewModel chat;

    private readonly GitViewModel git;

    private readonly Func<bool> isLooping;

    private readonly PromptCombinerViewModel editor;

    // Counts the times the panel was opened, so what a slow request ends with is not taken for the one on screen by then.
    private int turn;

    private bool isOpen;

    // What the submission is made of. Where the panel was opened for the message box, a prompt of the user's own among these is what the box holds, whatever text it has here.
    private IReadOnlyList<PromptPart> chosen = [new PromptPart { Text = string.Empty }];

    private bool isOfBox = true;

    private IReadOnlyList<PromptLabel> labels = [];

    // Told once what is submitted was taken, and when its parts were edited.
    private Action<IReadOnlyList<PromptPart>>? taken;

    private Action<IReadOnlyList<PromptPart>>? changed;

    private SubmitMode mode;

    private bool repeats;

    // The stored input the panel was opened on.
    private SavedInput? stored;

    // The files of what is submitted where they are not those of the message box, such as those of a stored input.
    private readonly ObservableCollection<ChatAttachment> ownFiles = [];

    private bool commitsNow;
    private bool planning;

    private bool commitsQueued = true;

    private LoopCommit commitsRuns;

    private string name = string.Empty;

    private bool useCurrentFiles;

    private bool? bringInChoice;

    /// <summary>
    /// Occurs when a side session was made, with what was submitted as its first task.
    /// </summary>
    public event Action<WorkspaceInfo>? SessionMade;

    /// <summary>
    /// Gets the settings of the loop that repeating it starts.
    /// </summary>
    public LoopViewModel Loop { get; }

    /// <summary>
    /// Gets or sets how the names the sessions of the main workspace have are told, so a session made of a stored input starts out with a name of its own.
    /// </summary>
    public Func<IEnumerable<string>>? SessionNames { get; set; }

    /// <summary>
    /// Gets or sets how the main workspace is made ready before a session is made of it, such as by sending what was edited of its settings.
    /// </summary>
    public Func<Guid, Task<bool>>? PrepareMain { get; set; }

    /// <summary>
    /// Gets or sets how it is told whether the AI of the main workspace works while a side session is on screen.
    /// </summary>
    public Func<Guid, bool>? IsMainWorking { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the panel is showing.
    /// </summary>
    public bool IsOpen
    {
        get => isOpen;
        set
        {
            // What edits the submission goes with the panel.
            if (Set(ref isOpen, value) && !value)
            {
                editor.IsOpen = false;
            }
        }
    }

    /// <summary>
    /// Gets what names the parts of what is submitted, in order: the saved prompts, and "Custom" for a prompt of the user's own, such as what is in the message box.
    /// </summary>
    public IReadOnlyList<PromptLabel> PromptLabels => labels;

    /// <summary>
    /// Gets the command that opens the listing on the parts of what is submitted, to add and remove them.
    /// </summary>
    public AsyncCommand EditPromptCommand { get; }

    /// <summary>
    /// Gets the files attached to what is submitted: those of the message box where the panel submits what it holds, and the panel's own otherwise.
    /// </summary>
    public ObservableCollection<ChatAttachment> Files => UsesBox ? chat.Attachments : ownFiles;

    /// <inheritdoc />
    public int MaxAttachment => chat.MaxAttachment;

    /// <summary>
    /// Gets the command that removes the <see cref="ChatAttachment" /> given as its parameter from <see cref="Files" />.
    /// </summary>
    public AsyncCommand RemoveFileCommand { get; }

    /// <summary>
    /// Gets or sets a value indicating whether it is given to the AI at once. Setting it to <see langword="false" /> changes nothing: another choice is made by setting that one.
    /// </summary>
    public bool IsSend
    {
        get => mode == SubmitMode.Send;
        set => Choose(SubmitMode.Send, value);
    }

    /// <summary>
    /// Gets or sets a value indicating whether it is queued behind the current work. Setting it to <see langword="false" /> changes nothing.
    /// </summary>
    public bool IsQueue
    {
        get => mode == SubmitMode.Queue;
        set => Choose(SubmitMode.Queue, value);
    }

    /// <summary>
    /// Gets or sets a value indicating whether it is asked in a hidden session, whose answer is added to the chat. Setting it to <see langword="false" /> changes nothing.
    /// </summary>
    public bool IsSpeculate
    {
        get => mode == SubmitMode.Speculate;
        set => Choose(SubmitMode.Speculate, value);
    }

    /// <summary>
    /// Gets or sets a value indicating whether it is kept as a draft. Setting it to <see langword="false" /> changes nothing.
    /// </summary>
    public bool IsDraft
    {
        get => mode == SubmitMode.Draft;
        set => Choose(SubmitMode.Draft, value);
    }

    /// <summary>
    /// Gets or sets a value indicating whether it starts a new session. Setting it to <see langword="false" /> changes nothing.
    /// </summary>
    public bool IsFork
    {
        get => mode == SubmitMode.Fork;
        set => Choose(SubmitMode.Fork, value);
    }

    /// <summary>
    /// Gets a value indicating whether it can be sent at once: not while this chat takes nothing at once, though a loop can be started while a commit that follows work is made, and not repeated while a loop runs.
    /// </summary>
    public bool CanSend => IsRepeating ? !isLooping() && (CanSendNow || chat.IsCommitting) : CanSendNow;

    /// <summary>
    /// Gets a value indicating whether asking a question in a hidden session is offered, which only the main session does since the hidden session is made from it.
    /// </summary>
    public bool ShowSpeculate => workspace.Side is null;

    /// <summary>
    /// Gets a value indicating whether it can be chosen whether it is repeated, which a new session is not.
    /// </summary>
    public bool ShowRepeat => mode is not (SubmitMode.Fork or SubmitMode.Speculate);

    /// <summary>
    /// Gets a value indicating whether it can be repeated: not sent at once while a loop runs or this chat takes nothing for the AI, other than during a commit that follows work.
    /// </summary>
    public bool CanRepeat => mode != SubmitMode.Send || !isLooping() && (CanSendNow || chat.IsCommitting);

    /// <summary>
    /// Gets or sets a value indicating whether it is sent once. Setting it to <see langword="false" /> changes nothing.
    /// </summary>
    public bool IsOnce
    {
        get => !repeats;
        set
        {
            if (value)
            {
                SetRepeats(false);
            }
        }
    }

    /// <summary>
    /// Gets or sets a value indicating whether it is repeated as a loop. Setting it to <see langword="false" /> changes nothing.
    /// </summary>
    public bool IsRepeat
    {
        get => repeats;
        set
        {
            if (value && CanRepeat)
            {
                SetRepeats(true);
            }
        }
    }

    /// <summary>
    /// Gets why choices are not offered, a line for each reason, or an empty text when all are.
    /// </summary>
    public string UnavailableNote => string.Join('\n', new[]
    {
        chat.BlockReason is { Length: > 0 } reason ? $"This chat cannot take it now: {char.ToLowerInvariant(reason[0])}{reason[1..]}." : null,
        isLooping() && stored?.IsLoop != true ? "A loop already runs, so a new one can only be queued." : null
    }.OfType<string>());

    /// <summary>
    /// Gets a value indicating whether some choice is not offered.
    /// </summary>
    public bool HasUnavailableNote => UnavailableNote.Length > 0;

    /// <summary>
    /// Gets a value indicating whether it can be chosen whether work in this chat is committed once it is done.
    /// </summary>
    public bool ShowCommitChoice => mode is not (SubmitMode.Fork or SubmitMode.Speculate) && git.IsRepo;

    /// <summary>
    /// Gets a value indicating whether the panel says that what is sent now joins work that is committed anyway.
    /// </summary>
    public bool ShowJoinsCommit => ShowCommitChoice && mode == SubmitMode.Send && !IsRepeating && chat.IsAiWorking && chat.IsAutoCommitOn;

    /// <summary>
    /// Gets a value indicating whether the settings of a loop show.
    /// </summary>
    public bool ShowLoop => IsRepeating;

    /// <summary>
    /// Gets a value indicating whether the settings of a new session show.
    /// </summary>
    public bool ShowSession => mode == SubmitMode.Fork;

    /// <summary>
    /// Gets a value indicating whether the settings of a new session or of a hidden session that answers show.
    /// </summary>
    public bool ShowSessionPanel => mode is SubmitMode.Fork or SubmitMode.Speculate;

    /// <summary>
    /// Gets a value indicating whether the text of a stored input is edited in the panel, which it is while it is the user's own as a whole.
    /// </summary>
    public bool ShowText => stored is not null && chosen is [{ IsCustom: true }];

    /// <summary>
    /// Gets a value indicating whether the parts of what is submitted are named instead.
    /// </summary>
    public bool ShowParts => !ShowText;

    /// <summary>
    /// Gets or sets the text of a stored input that is edited in the panel.
    /// </summary>
    public string PromptText
    {
        get => ShowText ? chosen[0].Text : string.Empty;
        set
        {
            // The text box tells of its text again as it closes, which is not a change.
            if (ShowText && value is not null && value != chosen[0].Text)
            {
                chosen = [chosen[0] with { Text = value }];
                Error = null;
                Raise(nameof(PromptText));
                ShowLabels();
                ConfirmCommand.Refresh();
            }
        }
    }

    /// <summary>
    /// Gets or sets a value indicating whether the changes are committed when the work is done, which for a loop is once it ends. Kept apart for sending, for queuing or keeping, and for a loop: off, on and off, unless a stored input says otherwise. Setting it to <see langword="false" /> changes nothing.
    /// </summary>
    public bool CommitsAfter
    {
        get => IsRepeating ? commitsRuns == LoopCommit.AtEnd : mode == SubmitMode.Send ? commitsNow : commitsQueued;
        set
        {
            if (value)
            {
                SetCommits(true, LoopCommit.AtEnd);
            }
        }
    }

    /// <summary>
    /// Gets or sets a value indicating whether the changes are committed after each run of a loop. Setting it to <see langword="false" /> changes nothing.
    /// </summary>
    public bool CommitsEachRound
    {
        get => IsRepeating && commitsRuns == LoopCommit.EachRound;
        set
        {
            if (value)
            {
                SetCommits(true, LoopCommit.EachRound);
            }
        }
    }

    /// <summary>
    /// Gets or sets a value indicating whether the changes of the work stay uncommitted. Setting it to <see langword="false" /> changes nothing.
    /// </summary>
    public bool KeepsChanges
    {
        get => IsRepeating ? commitsRuns == LoopCommit.Never : !CommitsAfter;
        set
        {
            if (value)
            {
                SetCommits(false, LoopCommit.Never);
            }
        }
    }

    /// <summary>
    /// Gets or sets the name of the new session.
    /// </summary>
    public string Name
    {
        get => name;
        set => Set(ref name, value ?? string.Empty);
    }

    /// <summary>
    /// Gets the pickers of the model, version and effort what is submitted is worked on with.
    /// </summary>
    public RunPickerViewModel Run { get; } = new(true);

    /// <summary>
    /// Gets whether the model and effort can be chosen.
    /// </summary>
    public bool CanChooseRun => !JoinsWork;

    /// <summary>
    /// Gets whether it has to be said why the model and effort cannot be chosen.
    /// </summary>
    public bool ShowRunNote => JoinsWork;

    /// <summary>
    /// Gets or sets a value indicating whether a new session starts from the files as they are, uncommitted changes included.
    /// </summary>
    public bool UseCurrentFiles
    {
        get => useCurrentFiles;
        set
        {
            if (Set(ref useCurrentFiles, value))
            {
                Raise(nameof(UseCurrentCommit));
            }
        }
    }

    /// <summary>
    /// Gets or sets a value indicating whether a new session starts from the current commit.
    /// </summary>
    public bool UseCurrentCommit
    {
        get => !useCurrentFiles;
        set => UseCurrentFiles = !value;
    }

    /// <summary>
    /// Gets or sets a value indicating whether the new session is brought into this workspace once its work is done, which it is until another choice is made. Setting it to <see langword="false" /> changes nothing.
    /// </summary>
    public bool BringsIn
    {
        get => bringInChoice ?? true;
        set
        {
            if (value)
            {
                SetBringIn(true);
            }
        }
    }

    /// <summary>
    /// Gets or sets a value indicating whether the new session stays separate once its work is done. Setting it to <see langword="false" /> changes nothing.
    /// </summary>
    public bool KeepsSeparate
    {
        get => !BringsIn;
        set
        {
            if (value)
            {
                SetBringIn(false);
            }
        }
    }

    /// <summary>
    /// Gets what the button that goes ahead says, which is what happens.
    /// </summary>
    public string ConfirmText => mode switch
    {
        SubmitMode.Fork => "Start Session",
        SubmitMode.Queue => "Queue",
        SubmitMode.Speculate => "Speculate",
        SubmitMode.Draft => "Save Draft",
        _ => IsRepeating ? "Start Loop" : "Send"
    };

    /// <summary>
    /// Gets the command that does what is chosen.
    /// </summary>
    public AsyncCommand ConfirmCommand { get; }

    /// <summary>
    /// Gets the command that closes the panel.
    /// </summary>
    public AsyncCommand CancelCommand { get; }

    private Guid MainId => workspace.Side?.ParentId ?? workspace.Id;

    private bool CanSendNow => chat.BlockReason is null;

    // The parts as they are submitted, with what the message box holds now.
    private IReadOnlyList<PromptPart> Parts => isOfBox ? [.. chosen.Select(part => part.IsCustom ? part with { Text = chat.Input.Trim() } : part)] : chosen;

    private bool UsesBox => isOfBox && chosen.Any(part => part.IsCustom);

    private string SubmittedText => PromptPart.Join(Parts);

    private bool HasFiles => Files.Count > 0;

    // What is sent into work that is under way joins it, which keeps what it was started with.
    private bool JoinsWork => mode == SubmitMode.Send && !IsRepeating && chat.IsAiWorking && !chat.IsCommitting;

    private bool IsRepeating => repeats && ShowRepeat;

    /// <inheritdoc />
    public void Attach(string name, ReadOnlyMemory<byte> data)
    {
        if (data.Length == 0 || data.Length > MaxAttachment)
        {
            Error = $"{name} is empty or larger than {MaxAttachment / 1024 / 1024} MB.";
            return;
        }

        Error = null;
        Files.Add(new() { Name = name, Data = data });
    }

    /// <inheritdoc />
    public void FailAttachment(string reason) => Error = $"The file could not be attached: {reason}";

    /// <summary>
    /// Takes note that a loop started or ended.
    /// </summary>
    public void LoopChanged() => RaiseModes();

    /// <summary>
    /// Opens the panel on sending to this chat, or queuing while the chat takes nothing at once or is paused at the usage limit.
    /// </summary>
    /// <param name="parts">The parts of the saved or combined prompt it submits, or <see langword="null" /> for what is in the message box.</param>
    /// <param name="sent">Run with the parts once what they make was sent, queued, kept, made a loop or given to a new session, if anything is to be.</param>
    /// <param name="edited">Run with the parts when they were edited, if anything is to be.</param>
    /// <param name="planned">Whether what is submitted is planned rather than done, or <see langword="null" /> for what the chat is set to.</param>
    /// <returns>A task that completes once what the panel shows and offers is read.</returns>
    public Task Open(IReadOnlyList<PromptPart>? parts = null, Action<IReadOnlyList<PromptPart>>? sent = null, Action<IReadOnlyList<PromptPart>>? edited = null, bool? planned = null)
    {
        Reset(parts ?? [new PromptPart { Text = string.Empty }], parts is null, null, sent, edited);
        SetPlanned(planned ?? chat.IsPlanning);
        // While paused at the usage limit, what is queued waits for the AI to resume.
        mode = CanSendNow && !chat.HasLimitPause ? SubmitMode.Send : SubmitMode.Queue;
        return Show(Loop.Prepare());
    }

    /// <summary>
    /// Opens the panel on what was chosen about a stored input, which what is then done takes the place of.
    /// </summary>
    /// <param name="input">The queued input or draft.</param>
    /// <returns>A task that completes once what the panel shows and offers is read.</returns>
    public Task OpenStored(SavedInput input)
    {
        MessageParts message = MessageParts.Parse(input.Text);
        (string body, IReadOnlyList<AttachedFile> files) = (message.Body, message.Files);
        Reset(input.Parts ?? [new PromptPart { Text = body }], false, input, used => _ = Discard(input.Id), null);
        foreach (AttachedFile file in files)
        {
            ownFiles.Add(new() { Name = file.Name, Data = ReadOnlyMemory<byte>.Empty, ServerPath = file.Path });
        }

        mode = input.IsQueued ? SubmitMode.Queue : SubmitMode.Draft;
        // It stays as it was written, and so does what was chosen about committing it.
        planning = message.IsPlan;
        repeats = input.Repeat is not null;
        commitsNow = commitsQueued = input.AutoCommit;
        // What was chosen for work that runs once stays chosen under the same name if it is made a loop.
        commitsRuns = input.Repeat is { } loop ? (loop with { AutoCommit = input.AutoCommit }).Commit : input.AutoCommit ? LoopCommit.AtEnd : LoopCommit.Never;
        Name = body.ToSessionName(SessionNames?.Invoke() ?? []);
        Run.Show(message.Run.For(workspace.Service));
        return Show(input.Repeat is { } repeat ? Loop.Load(repeat) : Loop.Prepare());
    }

    private void Reset(IReadOnlyList<PromptPart> parts, bool ofBox, SavedInput? input, Action<IReadOnlyList<PromptPart>>? sent, Action<IReadOnlyList<PromptPart>>? edited)
    {
        turn++;
        Error = null;
        editor.IsOpen = false;
        isOfBox = ofBox;
        chosen = parts;
        stored = input;
        ownFiles.Clear();
        taken = sent;
        changed = edited;
        repeats = false;
        commitsNow = false;
        commitsQueued = true;
        commitsRuns = LoopCommit.Never;
        planning = false;
        bringInChoice = null;
        Name = string.Empty;
        Run.Show(RunChoice.Default);
    }

    // A plan is not committed by itself: it goes in with its implementation.
    private void SetPlanned(bool value)
    {
        planning = value;
        commitsQueued = !value;
    }

    private Task Show(Task loop)
    {
        // Decided as the panel opens and left alone after that: unfinished work of a busy AI is best left behind.
        UseCurrentFiles = !(workspace.Side is null ? chat.IsAiWorking : IsMainWorking?.Invoke(MainId) == true);
        Raise(nameof(UseCurrentCommit));
        ShowLabels();
        RaiseModes();
        IsOpen = true;
        return Task.WhenAll(loop, ListModels());
    }

    // Without the list the panel still offers leaving it to the workspace, and keeps what a stored message chose.
    private async Task ListModels()
    {
        try
        {
            ModelCatalog? listed = await connection.ListModels(null, workspace.Id, CancellationToken.None);

            if (listed is not null)
            {
                Run.List(listed);
            }
        }
        catch (Exception exception) when (exception is IOException or SocketException or RemoteException or UnauthorizedAccessException or InvalidDataException or ObjectDisposedException)
        {
        }
    }

    private void Choose(SubmitMode wanted, bool selected)
    {
        bool offered = wanted switch
        {
            SubmitMode.Send => CanSend,
            SubmitMode.Speculate => ShowSpeculate,
            _ => true
        };

        if (!selected || mode == wanted || !offered)
        {
            return;
        }

        mode = wanted;
        Error = null;
        RaiseModes();
    }

    private void SetRepeats(bool value)
    {
        if (repeats != value)
        {
            repeats = value;
            Error = null;
            RaiseModes();
        }
    }

    private void SetCommits(bool value, LoopCommit ofLoop)
    {
        if (IsRepeating)
        {
            commitsRuns = ofLoop;
        }
        else if (mode == SubmitMode.Send)
        {
            commitsNow = value;
        }
        else
        {
            commitsQueued = value;
        }

        Raise(nameof(CommitsAfter));
        Raise(nameof(CommitsEachRound));
        Raise(nameof(KeepsChanges));
    }

    private void SetBringIn(bool value)
    {
        bringInChoice = value;
        RaiseBringIn();
    }

    private void RaiseBringIn()
    {
        Raise(nameof(BringsIn));
        Raise(nameof(KeepsSeparate));
    }

    private void RaiseModes()
    {
        foreach (string property in (string[])
        [
            nameof(IsSend), nameof(IsQueue), nameof(IsSpeculate), nameof(IsDraft), nameof(IsFork), nameof(CanSend), nameof(ShowSpeculate), nameof(ShowSessionPanel), nameof(ShowRepeat), nameof(CanRepeat), nameof(IsOnce), nameof(IsRepeat),
            nameof(UnavailableNote), nameof(HasUnavailableNote), nameof(ShowCommitChoice), nameof(ShowJoinsCommit), nameof(CommitsAfter), nameof(CommitsEachRound), nameof(KeepsChanges), nameof(ShowLoop), nameof(ShowSession),
            nameof(ConfirmText), nameof(ShowText), nameof(ShowParts), nameof(PromptText), nameof(Files), nameof(CanChooseRun), nameof(ShowRunNote)
        ])
        {
            Raise(property);
        }

        ShowLabels();
        RaiseBringIn();
        ConfirmCommand.Refresh();
    }

    private void FilesChanged()
    {
        if (isOpen)
        {
            RaiseModes();
        }
    }

    // Uploads the files that are not on the server yet, telling whether the panel can go on with them.
    private async Task<bool> Upload()
    {
        ObservableCollection<ChatAttachment> files = Files;
        int mine = turn;

        bool uploaded = await Attempt(() => files.Upload(connection, workspace.Id));

        if (!uploaded && (mine != turn || !isOpen))
        {
            chat.Show(Error!);
        }

        return uploaded && mine == turn && isOpen;
    }

    private bool CanConfirm()
    {
        if (!HasFiles && SubmittedText.Length == 0)
        {
            return false;
        }

        bool boxed = UsesBox && chat.HasContent;

        return mode switch
        {
            SubmitMode.Fork or SubmitMode.Draft => true,
            SubmitMode.Queue => !boxed || chat.QueueCommand.CanExecute(null),
            _ => IsRepeating || !boxed ? CanSend : chat.SendCommand.CanExecute(null)
        };
    }

    private async Task Confirm()
    {
        if (!CanConfirm())
        {
            return;
        }

        Error = null;

        // The message box uploads its own files as it sends or stores them; everything else needs their names on the server first.
        if ((mode is SubmitMode.Fork or SubmitMode.Speculate || IsRepeating || !UsesBox) && !await Upload())
        {
            return;
        }

        // What was chosen about a stored input takes its place, so nothing is done once it was sent or removed elsewhere.
        if (stored is { } input && chat.SavedInputs.All(entry => entry.Id != input.Id))
        {
            Error = "That input is no longer there.";
            return;
        }

        switch (mode)
        {
            case SubmitMode.Fork:
                await StartSession();
                break;
            case SubmitMode.Speculate:
                await AskQuestion();
                break;
            case SubmitMode.Queue or SubmitMode.Draft:
                await Store(mode == SubmitMode.Queue);
                break;
            default:
                if (IsRepeating)
                {
                    await StartLoop();
                }
                else
                {
                    await SendOnce();
                }

                break;
        }
    }

    private async Task SendOnce()
    {
        bool commit = git.IsRepo && commitsNow;
        IsOpen = false;
        // The list of stored inputs would hide what was sent.
        chat.IsStoredInputsOpen = false;

        if (UsesBox)
        {
            await chat.SendTyped(commit, Composer());
            return;
        }

        await chat.SendPrompt(Written(SubmittedText), commit, Taken());
    }

    private async Task Store(bool queue)
    {
        bool commit = IsRepeating ? commitsRuns != LoopCommit.Never && git.IsRepo : commitsQueued;
        // A prompt of the user's own that holds nothing is no part of what is stored.
        List<PromptPart> parts = [.. Parts.Where(part => part.Text.Length > 0)];
        LoopSettings? repeat = null;

        if (IsRepeating && (repeat = Repetition()) is null)
        {
            return;
        }

        if (IsRepeating)
        {
            repeat = repeat!.Committing(commit ? commitsRuns : LoopCommit.Never);
        }

        InputOptions Chosen(string text) => new() { Text = text, AutoCommit = commit, Parts = PromptPart.Kept(text, parts), Repeat = repeat is null ? null : repeat with { Prompt = text, Parts = PromptPart.Kept(text, parts), AutoCommit = commit, CommitAtEnd = commit && repeat.CommitAtEnd } };

        if (stored is { } input)
        {
            InputOptions options = Chosen(Written(SubmittedText));
            await Request(async () => await (queue ? connection.QueueInput(workspace.Id, options, input.Id, CancellationToken.None) : connection.SaveInput(workspace.Id, options, input.Id, CancellationToken.None)), () => { });
            return;
        }

        IsOpen = false;

        if (UsesBox)
        {
            Func<string, string> compose = Composer();
            await chat.StoreTyped(queue, typed => Chosen(compose(typed)));
            return;
        }

        await chat.StorePrompt(queue, Chosen(Written(SubmittedText)), Taken());
    }

    // The text with the lines that carry what was chosen for running it, which work it joins has no use for.
    private string WithRun(string text) => PromptPart.Attach(text, JoinsWork ? string.Empty : Run.Choice.Lines);

    // The text with the lines that carry what was chosen for running it and name the attached files that are on the server.
    private string Written(string text) => Planned(PromptPart.Attach(WithRun(text), string.Join('\n', Files.Where(file => file.ServerPath is not null).Select(file => $"Attached file: {file.ServerPath}"))), planning && !IsSpeculate, Files.Count > 0);

    // The line of plan mode goes only with something to plan, also into work it joins. A question is only answered anyway.
    private string Planned(string prompt, bool planned, bool hasFiles) => PlanMode.Mark(prompt, planned && (hasFiles || PromptPart.Split(prompt).Body.Length > 0));

    // The loop as it is chosen, or null when that is not enough for one, which the panel then says.
    private LoopSettings? Repetition()
    {
        try
        {
            return Loop.Build(DateTimeOffset.Now, Written(SubmittedText));
        }
        catch (InvalidOperationException exception)
        {
            Error = exception.Message;
            return null;
        }
    }

    // Makes the prompt out of what the message box holds as it is taken, with the parts as they are now.
    private Func<string, string> Composer()
    {
        IReadOnlyList<PromptPart> parts = chosen;
        string run = WithRun(string.Empty);
        bool planned = planning;
        bool hasFiles = Files.Count > 0;
        return typed => Planned(PromptPart.Attach(PromptPart.Join(parts.Select(part => part.IsCustom ? part with { Text = typed } : part)), run), planned, hasFiles);
    }

    // What to run once what is submitted now was taken, which the panel may be about something else by then.
    private Action? Taken()
    {
        if (taken is not { } sent)
        {
            return null;
        }

        IReadOnlyList<PromptPart> parts = Parts;
        return () => sent(parts);
    }

    private Task EditPrompt()
    {
        if (!isOpen)
        {
            return Task.CompletedTask;
        }

        int mine = turn;
        IReadOnlyList<PromptPart> parts = Parts;
        // The box of a prompt that came from the message box holds what that does, also while it is left out.
        string custom = isOfBox ? chat.Input.Trim() : parts.FirstOrDefault(part => part.IsCustom)?.Text ?? string.Empty;
        return editor.Edit(parts, custom, HasFiles, edited =>
        {
            if (mine == turn && isOpen)
            {
                Apply(edited);
            }
        });
    }

    private void Apply(IReadOnlyList<PromptPart> parts)
    {
        // What is typed here for the message box is typed into it.
        if (isOfBox && parts.FirstOrDefault(part => part.IsCustom) is { } own && own.Text != chat.Input.Trim())
        {
            chat.Input = own.Text;
        }

        chosen = parts;
        Error = null;
        changed?.Invoke(parts);

        // Which files are attached depends on whether the message box is still a part of it.

        ShowLabels();
        RaiseModes();
    }

    private void ShowLabels()
    {
        IReadOnlyList<PromptLabel> shown =
        [
            .. Parts.Select(part => new PromptLabel
            {
                Title = part.Title,
                Text = part.IsCustom ? string.Join('\n', new[] { part.Text }.Where(text => text.Length > 0).Concat(Files.Select(file => $"Attached file: {file.Name}"))) : part.Text
            })
        ];

        // Labels made anew would close a tooltip that is being read.
        if (!shown.SequenceEqual(labels))
        {
            labels = shown;
            Raise(nameof(PromptLabels));
        }
    }

    private async Task StartLoop()
    {
        string typed = chat.Input;
        bool sendsTyped = UsesBox;
        List<ChatAttachment> sending = sendsTyped ? [.. chat.Attachments] : [];
        Action? sent = Taken();
        // A prompt of the user's own that holds nothing is no part of what is sent.
        List<PromptPart> parts = [.. Parts.Where(part => part.Text.Length > 0)];

        if (Repetition() is not { } settings)
        {
            return;
        }

        settings = settings.Committing(git.IsRepo ? commitsRuns : LoopCommit.Never) with { Parts = PromptPart.Kept(settings.Prompt, parts) };
        await Request(async () => await connection.StartLoop(workspace.Id, settings, CancellationToken.None), () =>
        {
            chat.Notice = null;

            if (sendsTyped)
            {
                Take(typed);
                sending.ForEach(file => chat.Attachments.Remove(file));
            }

            sent?.Invoke();
        });
    }

    private async Task Discard(Guid inputId)
    {
        if (!await Attempt(() => connection.DiscardSavedInput(workspace.Id, inputId, CancellationToken.None)))
        {
            chat.Show(Error!);
        }
    }

    private async Task StartSession()
    {
        string given = name.Trim();
        bool fromBox = UsesBox;
        Action? sent = Taken();
        string typed = chat.Input;
        List<ChatAttachment> sending = fromBox ? [.. chat.Attachments] : [];
        // The session is given copies of the files.
        string task = Written(SubmittedText);

        if (given.Length == 0)
        {
            Error = "Enter a name.";
            return;
        }

        bool bringIn = BringsIn;

        SideSessionStart start = useCurrentFiles ? SideSessionStart.Files : SideSessionStart.Commit;
        Guid main = MainId;
        WorkspaceInfo? session = null;
        await Request(async () =>
        {
            if (PrepareMain is not null && !await PrepareMain(main))
            {
                throw new RemoteException("The workspace's settings could not be saved.");
            }

            session = await connection.CreateSideSession(main, given, start, task, bringIn, CancellationToken.None);
        }, () =>
        {
            if (fromBox)
            {
                Take(typed);
                sending.ForEach(file => chat.Attachments.Remove(file));
            }

            sent?.Invoke();
            SessionMade?.Invoke(session!);
        });
    }

    private async Task AskQuestion()
    {
        bool fromBox = UsesBox;
        Action? sent = Taken();
        string typed = chat.Input;
        List<ChatAttachment> sending = fromBox ? [.. chat.Attachments] : [];
        string question = Written(SubmittedText);
        SideSessionStart start = useCurrentFiles ? SideSessionStart.Files : SideSessionStart.Commit;
        Guid main = MainId;
        await Request(async () =>
        {
            if (PrepareMain is not null && !await PrepareMain(main))
            {
                throw new RemoteException("The workspace's settings could not be saved.");
            }

            await connection.Speculate(main, start, question, CancellationToken.None);
        }, () =>
        {
            if (fromBox)
            {
                Take(typed);
                sending.ForEach(file => chat.Attachments.Remove(file));
            }

            sent?.Invoke();
        });
    }

    // What went where it was asked to leaves the message box, unless it was changed meanwhile.
    private void Take(string typed)
    {
        if (chat.Input == typed)
        {
            chat.Input = string.Empty;
        }
    }

    // A failure shows in the panel, or in the chat once the panel it was asked in is gone.
    private async Task Request(Func<Task> request, Action done)
    {
        int mine = turn;

        if (!await Attempt(request))
        {
            if (mine != turn || !isOpen)
            {
                chat.Show(Error!);
            }

            return;
        }

        if (mine == turn)
        {
            IsOpen = false;
        }

        done();
    }
}
