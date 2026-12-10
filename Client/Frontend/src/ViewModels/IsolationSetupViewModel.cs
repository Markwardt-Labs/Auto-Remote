namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The server settings section that shows what the server's computer needs for isolated workspaces and has the server install and configure it.
/// </summary>
internal sealed class IsolationSetupViewModel : ViewModelBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="IsolationSetupViewModel" /> class.
    /// </summary>
    /// <param name="connection">The server connection.</param>
    public IsolationSetupViewModel(IServerConnection connection)
    {
        this.connection = connection;
        CheckCommand = new AsyncCommand(_ => Check());
        ConfigureCommand = new AsyncCommand(_ => Configure());
        InstructionsCommand = new AsyncCommand(_ => Instructions());
    }

    private readonly IServerConnection connection;

    private bool isSupported = true;

    private string? output;

    private string? manualCommand;

    private string? family;

    /// <summary>
    /// Gets the requirements and whether each is met.
    /// </summary>
    public ObservableCollection<SetupCheckRow> Checks { get; } = [];

    /// <summary>
    /// Gets a value indicating whether the server's computer is one that can be configured.
    /// </summary>
    public bool IsSupported
    {
        get => isSupported;
        private set => Set(ref isSupported, value);
    }

    /// <summary>
    /// Gets the distribution family the server recognized, or <see langword="null" />.
    /// </summary>
    public string? Family
    {
        get => family;
        private set => Set(ref family, value);
    }

    /// <summary>
    /// Gets what the configuration printed, or <see langword="null" /> before it ran.
    /// </summary>
    public string? Output
    {
        get => output;
        private set
        {
            if (Set(ref output, value))
            {
                Raise(nameof(HasOutput));
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether output shows.
    /// </summary>
    public bool HasOutput => output is not null;

    /// <summary>
    /// Gets the command to run in a terminal on the server's computer when the server could not get administrator rights, or <see langword="null" />.
    /// </summary>
    public string? ManualCommand
    {
        get => manualCommand;
        private set
        {
            if (Set(ref manualCommand, value))
            {
                Raise(nameof(HasManualCommand));
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether a command to run by hand shows.
    /// </summary>
    public bool HasManualCommand => manualCommand is not null;

    /// <summary>
    /// Gets the command that checks the server's computer again.
    /// </summary>
    public AsyncCommand CheckCommand { get; }

    /// <summary>
    /// Gets the command that has the server configure its computer.
    /// </summary>
    public AsyncCommand ConfigureCommand { get; }

    /// <summary>
    /// Gets the command that shows the steps to configure the computer by hand.
    /// </summary>
    public AsyncCommand InstructionsCommand { get; }

    /// <summary>
    /// Reads the state of the server's computer.
    /// </summary>
    /// <returns>A task that completes once it is read.</returns>
    public Task Load() => Check();

    private async Task Check()
    {
        IsolationSetup? read = null;

        if (await Attempt(async () => read = await connection.GetIsolationSetup(CancellationToken.None)) && read is not null)
        {
            Show(read);
        }
    }

    private async Task Configure()
    {
        IsolationSetup? read = null;

        if (await Attempt(async () => read = await connection.ConfigureIsolation(CancellationToken.None)) && read is not null)
        {
            Show(read);
        }
    }

    private async Task Instructions()
    {
        IsolationSetup? read = null;

        if (await Attempt(async () => read = await connection.GetIsolationInstructions(CancellationToken.None)) && read is not null)
        {
            Show(read);
        }
    }

    private void Show(IsolationSetup setup)
    {
        IsSupported = setup.IsSupported;
        Family = setup.Family;
        Output = setup.Output;
        ManualCommand = setup.ManualCommand;
        Checks.Clear();

        foreach (SetupCheck check in setup.Checks)
        {
            Checks.Add(new SetupCheckRow(check));
        }
    }
}
