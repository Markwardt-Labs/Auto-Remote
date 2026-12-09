namespace Markwardt.AutoRemote.Client;

/// <summary>
/// How the connection to a server stands.
/// </summary>
internal enum ServerState
{
    /// <summary>
    /// The client is reaching for the server.
    /// </summary>
    Connecting,

    /// <summary>
    /// The server is connected.
    /// </summary>
    Connected,

    /// <summary>
    /// The server could not be reached.
    /// </summary>
    Offline,
}
