namespace Markwardt.AutoRemote.Server;

/// <summary>
/// The server's settings, loaded from the JSON config file.
/// </summary>
internal sealed record ServerConfig
{
    /// <summary>
    /// Gets the port every client connects to, over secure WebSocket (52679 unless set).
    /// </summary>
    public int Port { get; init; } = 52679;

    /// <summary>
    /// Gets the key a client must supply to connect.
    /// </summary>
    public required string Key { get; init; }

    /// <summary>
    /// Gets the folder holding what the server stores, such as the workspaces file, their chats and the generated certificate. Created when missing; the <c>AutoRemote</c> folder of the server user's application data unless set.
    /// </summary>
    public string DataFolder { get; init; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AutoRemote");

    /// <summary>
    /// Gets how many days chat messages and activity are kept before they are removed; at least 1.
    /// </summary>
    public int HistoryDays { get; init; } = 30;

    /// <summary>
    /// Gets the folder the side sessions of workspaces are stored in, which must be outside every workspace; the <c>sessions</c> folder of <see cref="DataFolder" /> unless set. A change applies to sessions made afterwards.
    /// </summary>
    public string? SessionsFolder { get; init; }

    /// <summary>
    /// Gets the existing folder that browsing for a new workspace's folder starts in; the server user's home folder unless set.
    /// </summary>
    public string DefaultFolder { get; init; } = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>
    /// Gets the .NET command that runs scripts with <c>run --file</c>.
    /// </summary>
    public string DotnetCommand { get; init; } = "dotnet";

    /// <summary>
    /// Gets the PFX certificate file presented to clients; when empty, a self-signed certificate is created in the data folder.
    /// </summary>
    public string? CertificateFile { get; init; }

    /// <summary>
    /// Gets the password of the PFX certificate, if it has one.
    /// </summary>
    public string? CertificatePassword { get; init; }

    /// <summary>
    /// Gets the address guests reach the server at, as <c>host</c> or <c>host:port</c>, which the invitations and links of new guest keys name in place of the address the owner connects with. Without a port it is the server's port, or 443 when written as an <c>https://</c> address.
    /// </summary>
    public string? PublicAddress { get; init; }

    /// <summary>
    /// Gets the Whisper model that turns speech into text inside the server for voice input: a model name such as <c>small.en</c>, downloaded into the <c>models</c> folder of the data folder the first time, or the path of an existing <c>ggml</c> model file. Empty turns the built-in voice input off, unless <see cref="SpeechCommand" /> is set.
    /// </summary>
    public string? SpeechModel { get; init; } = "small.en";

    /// <summary>
    /// Gets the executable that turns speech into text for voice input instead of the built-in <see cref="SpeechModel" />; when empty, the built-in one is used.
    /// </summary>
    public string? SpeechCommand { get; init; }

    /// <summary>
    /// Gets the arguments of the speech command, in which <c>{file}</c> stands for the path of the recorded WAV file; the command prints the text to its standard output.
    /// </summary>
    public IReadOnlyList<string> SpeechArguments { get; init; } = [];

    /// <summary>
    /// Gets a value indicating whether an owner may create guest keys for a workspace that is not isolated, where a guest runs commands with the rights of the user the server runs as. It is off: a key then needs the workspace to be isolated (the owner is offered to make it so), and with the setting on the owner still has to confirm a warning.
    /// </summary>
    public bool GuestKeysWithoutIsolation { get; init; }

    /// <summary>
    /// Gets the Incus command that runs isolated workspaces.
    /// </summary>
    public string IncusCommand { get; init; } = "incus";

    /// <summary>
    /// Gets how an isolated workspace's virtual machine is made: the image, the processors, the memory and the size of its own disk.
    /// </summary>
    public IsolationLimits Isolation { get; init; } = new();

    /// <summary>
    /// Gets the accounts of this machine that a desktop client running as them may ask for the port and access key, so that its connect screen can offer one button for this server. Not set (the default) allows every regular user account, which leaves out the accounts of the system and its services; an empty list turns the local channel off; otherwise exactly the named accounts are allowed.
    /// </summary>
    public IReadOnlyList<string>? LocalUsers { get; init; }

    /// <summary>
    /// Gets the settings the file holds that this release does not read, by name as written. Only used to take the AI settings of an older release over once (see <see cref="IPrompterHost.Configure" />).
    /// </summary>
    [JsonExtensionData]
    public IDictionary<string, JsonElement>? Other { get; init; }
}
