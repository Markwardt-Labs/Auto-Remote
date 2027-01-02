namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The new workspace screen: make a folder, pick an existing one or clone a repository on the server, and choose the AI provider the workspace runs on for good, with an optional API key for its session, and the group it is filed in.
/// </summary>
internal sealed class NewWorkspaceViewModel : ViewModelBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="NewWorkspaceViewModel" /> class.
    /// </summary>
    /// <param name="connection">The server connection.</param>
    public NewWorkspaceViewModel(IServerConnection connection)
    {
        this.connection = connection;
        Browser = new FolderBrowserViewModel(connection);
        Provider = new ProviderPickerViewModel(connection);
        Group = new GroupPickerViewModel();
        SubmitCommand = new AsyncCommand(_ => Submit(), () => CanSubmit);
        ChooseSourceCommand = new AsyncCommand(parameter =>
        {
            if (parameter is string chosen)
            {
                Choose(Enum.Parse<WorkspaceSource>(chosen));
            }

            return Task.CompletedTask;
        });
        ToggleNewFolderCommand = new AsyncCommand(_ =>
        {
            IsAddingFolder = !isAddingFolder;
            return Task.CompletedTask;
        });
        Browser.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(FolderBrowserViewModel.CurrentPath))
            {
                IsAddingFolder = false;
                Update();
            }
        };
        CancelCommand = new AsyncCommand(_ =>
        {
            Cancelled?.Invoke();
            return Task.CompletedTask;
        });
    }

    private readonly IServerConnection connection;

    private WorkspaceSource source = WorkspaceSource.NewFolder;

    private string url = string.Empty;

    private string name = string.Empty;

    private bool isAddingFolder;

    private bool isSubmitting;

    /// <summary>
    /// Raised with the workspace once it is created.
    /// </summary>
    public event Action<WorkspaceInfo>? Created;

    /// <summary>
    /// Raised when the user backs out.
    /// </summary>
    public event Action? Cancelled;

    /// <summary>
    /// Gets the folder browser that picks the workspace's folder, or the folder a new one or a clone is made in.
    /// </summary>
    public FolderBrowserViewModel Browser { get; }

    /// <summary>
    /// Gets the choice of the provider the workspace runs on for good.
    /// </summary>
    public ProviderPickerViewModel Provider { get; }

    /// <summary>
    /// Gets the choice of the group the workspace is filed in.
    /// </summary>
    public GroupPickerViewModel Group { get; }

    /// <summary>
    /// Gets or sets a value indicating whether the git repository of the new workspace is tracked, which is what new workspaces default to until chosen.
    /// </summary>
    public bool IsTracked
    {
        get => tracked ?? Provider.Defaults.IsTracked;
        set
        {
            if (IsTracked != value)
            {
                tracked = value;
                Raise(nameof(IsTracked));
            }
        }
    }

    /// <summary>
    /// Gets or sets a value indicating whether the workspace runs in its own virtual machine.
    /// </summary>
    public bool IsIsolated
    {
        get => isolated;
        set
        {
            if (Set(ref isolated, value))
            {
                Raise(nameof(ShowNotice));
            }
        }
    }

    /// <summary>
    /// Gets what the user must do before the server can isolate a workspace, or <see langword="null" /> when it can.
    /// </summary>
    public string? IsolationNotice
    {
        get => notice;
        private set
        {
            if (Set(ref notice, value))
            {
                Raise(nameof(ShowNotice));
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether the notice shows, which is when isolation is wanted but the server cannot do it.
    /// </summary>
    public bool ShowNotice => isolated && notice is not null;

    /// <summary>
    /// Gets where the files of the workspace come from.
    /// </summary>
    public WorkspaceSource Source
    {
        get => source;
        private set
        {
            if (Set(ref source, value))
            {
                Error = null;
                IsAddingFolder = false;
                Raise(nameof(IsNewFolder));
                Raise(nameof(IsExistingFolder));
                Raise(nameof(IsRepository));
                Raise(nameof(TakesName));
                Raise(nameof(LocationLabel));
                Raise(nameof(SubmitText));
                Update();
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether a folder is made for the workspace.
    /// </summary>
    public bool IsNewFolder => source == WorkspaceSource.NewFolder;

    /// <summary>
    /// Gets a value indicating whether the workspace is started in a folder that is already there.
    /// </summary>
    public bool IsExistingFolder => source == WorkspaceSource.ExistingFolder;

    /// <summary>
    /// Gets a value indicating whether a repository is cloned for the workspace.
    /// </summary>
    public bool IsRepository => source == WorkspaceSource.Repository;

    /// <summary>
    /// Gets a value indicating whether the folder that is made is given a name.
    /// </summary>
    public bool TakesName => source != WorkspaceSource.ExistingFolder;

    /// <summary>
    /// Gets or sets the URL of the repository to clone.
    /// </summary>
    public string Url
    {
        get => url;
        set
        {
            if (Set(ref url, value))
            {
                Raise(nameof(NamePlaceholder));
                Update();
            }
        }
    }

    /// <summary>
    /// Gets or sets the name of the folder that is made; a clone with none is named after the repository.
    /// </summary>
    public string Name
    {
        get => name;
        set
        {
            if (Set(ref name, value))
            {
                Update();
            }
        }
    }

    /// <summary>
    /// Gets the name a clone gets when none is typed.
    /// </summary>
    public string NamePlaceholder => source == WorkspaceSource.Repository ? RepositoryName : string.Empty;

    /// <summary>
    /// Gets what the folder browser picks.
    /// </summary>
    public string LocationLabel => source switch
    {
        WorkspaceSource.ExistingFolder => "Folder",
        WorkspaceSource.Repository => "Clone Into",
        _ => "Create In"
    };

    /// <summary>
    /// Gets the folder the workspace will work in, empty while that is not yet known.
    /// </summary>
    public string Target
    {
        get
        {
            if (!Browser.CanChoose)
            {
                return string.Empty;
            }

            if (source == WorkspaceSource.ExistingFolder)
            {
                return Browser.CurrentPath;
            }

            string folder = name.Trim().Length > 0 || source == WorkspaceSource.NewFolder ? name.Trim() : RepositoryName;
            char separator = Browser.CurrentPath.Contains('\\') ? '\\' : '/';
            return folder.Length == 0 ? string.Empty : $"{Browser.CurrentPath.TrimEnd(separator)}{separator}{folder}";
        }
    }

    /// <summary>
    /// Gets a value indicating whether <see cref="Target" /> is known.
    /// </summary>
    public bool HasTarget => Target.Length > 0;

    /// <summary>
    /// Gets a value indicating whether the box for a new folder to clone into shows.
    /// </summary>
    public bool IsAddingFolder
    {
        get => isAddingFolder;
        private set => Set(ref isAddingFolder, value);
    }

    /// <summary>
    /// Gets a value indicating whether a repository is being cloned.
    /// </summary>
    public bool IsCloning => isSubmitting && source == WorkspaceSource.Repository;

    /// <summary>
    /// Gets the text of the button that makes the workspace.
    /// </summary>
    public string SubmitText => source == WorkspaceSource.Repository ? "Clone Repository" : "Create Workspace";

    /// <summary>
    /// Gets the command that makes the workspace.
    /// </summary>
    public AsyncCommand SubmitCommand { get; }

    /// <summary>
    /// Gets the command that chooses where the files come from, named by its parameter.
    /// </summary>
    public AsyncCommand ChooseSourceCommand { get; }

    /// <summary>
    /// Gets the command that shows or hides the box for a new folder to clone into.
    /// </summary>
    public AsyncCommand ToggleNewFolderCommand { get; }

    /// <summary>
    /// Gets the command that backs out.
    /// </summary>
    public AsyncCommand CancelCommand { get; }

    private bool CanSubmit => !isSubmitting && Browser.CanChoose && source switch
    {
        WorkspaceSource.NewFolder => !string.IsNullOrWhiteSpace(name),
        WorkspaceSource.Repository => !string.IsNullOrWhiteSpace(url),
        _ => true
    };

    private string RepositoryName
    {
        get
        {
            string trimmed = url.Trim().TrimEnd('/', '\\');
            string last = trimmed[(trimmed.LastIndexOfAny(['/', '\\', ':']) + 1)..];
            return last.EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? last[..^4] : last;
        }
    }

    /// <summary>
    /// Shows the folder browser at the server's default folder and selects the default provider.
    /// </summary>
    /// <returns>A task that completes once both are shown.</returns>
    public async Task Open()
    {
        await Provider.Load();
        Raise(nameof(IsTracked));
        await Group.Load(connection);
        await Browser.Start();
        IsolationStatus? status = null;

        if (await Attempt(async () => status = await connection.GetIsolation(null, CancellationToken.None)) && status is not null)
        {
            IsolationNotice = status.Notice;
        }
    }

    private void Choose(WorkspaceSource chosen)
    {
        if (!isSubmitting)
        {
            Source = chosen;
        }
    }

    private void Update()
    {
        Raise(nameof(NamePlaceholder));
        Raise(nameof(Target));
        Raise(nameof(HasTarget));
        SubmitCommand.Refresh();
    }

    private bool isolated;

    private bool? tracked;

    private string? notice;

    private void SetSubmitting(bool value)
    {
        isSubmitting = value;
        Raise(nameof(IsCloning));
        SubmitCommand.Refresh();
    }

    private RemoteRequest Request(RemoteCommand command, string path)
        => new() { Id = 0, Command = command, Path = path, Service = Provider.Service, ApiKey = Provider.Key, Account = Provider.Account, GroupId = Group.GroupId, Isolated = isolated ? true : null };

    private async Task Submit()
    {
        if (!CanSubmit)
        {
            return;
        }

        if (isolated && notice is not null)
        {
            Error = notice;
            return;
        }

        WorkspaceInfo? workspace = null;
        FolderListing? made = null;
        WorkspaceSource chosen = source;
        string parent = Browser.CurrentPath;
        SetSubmitting(true);

        bool done = await Attempt(async () =>
        {
            if (chosen == WorkspaceSource.Repository)
            {
                string? folderName = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
                if (Provider.Account is not null)
                {
                    workspace = await connection.CreateForAccount(Request(RemoteCommand.CloneWorkspace, parent) with { Url = url.Trim(), Name = folderName }, CancellationToken.None);
                    return;
                }

                workspace = isolated
                    ? await connection.CloneIsolatedWorkspace(url.Trim(), parent, folderName, Provider.Service, Provider.Key, Group.GroupId, CancellationToken.None)
                    : await connection.CloneWorkspace(url.Trim(), parent, folderName, Provider.Service, Provider.Key, Group.GroupId, CancellationToken.None);
                return;
            }

            if (chosen == WorkspaceSource.NewFolder)
            {
                made = await connection.CreateFolder(parent, name.Trim(), CancellationToken.None);
            }

            if (Provider.Account is not null)
            {
                workspace = await connection.CreateForAccount(Request(RemoteCommand.CreateWorkspace, made?.Path ?? parent), CancellationToken.None);
                return;
            }

            workspace = isolated
                ? await connection.CreateIsolatedWorkspace(made?.Path ?? parent, Provider.Service, Provider.Key, Group.GroupId, CancellationToken.None)
                : await connection.CreateWorkspace(made?.Path ?? parent, Provider.Service, Provider.Key, Group.GroupId, CancellationToken.None);
        });

        SetSubmitting(false);

        if (done && workspace is not null && tracked is { } wanted && wanted != workspace.IsTracked)
        {
            done = await Attempt(async () => workspace = await connection.SetTracking(workspace.Id, wanted, CancellationToken.None));
        }

        if (done && workspace is not null)
        {
            Created?.Invoke(workspace);
        }
        else if (made is not null)
        {
            // The folder is there now, so trying again is about that folder rather than making it once more.
            string? failure = Error;
            await Browser.Start(made.Path);
            Source = WorkspaceSource.ExistingFolder;
            Error = failure;
        }
    }
}
