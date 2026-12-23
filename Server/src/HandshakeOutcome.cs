namespace Markwardt.AutoRemote.Server;

/// <summary>
/// How a <see cref="IHandshake" /> ended.
/// </summary>
internal enum HandshakeOutcome
{
    /// <summary>
    /// The client supplied the correct key.
    /// </summary>
    Accepted,

    /// <summary>
    /// The client supplied a different key.
    /// </summary>
    WrongKey,

    /// <summary>
    /// The client closed the connection, sent more than the allowed length or sent something that is not a handshake line.
    /// </summary>
    Invalid,

    /// <summary>
    /// A guest key was accepted.
    /// </summary>
    Guest,

    /// <summary>
    /// Someone was let into the tracker of a workspace through public access.
    /// </summary>
    Public,

    /// <summary>
    /// Public access was asked for and not given, with the reason told to the client.
    /// </summary>
    NotPublic,

    /// <summary>
    /// The client asked whether a link name is open to the public, and was told, without being let in.
    /// </summary>
    Asked,

    /// <summary>
    /// No complete handshake line arrived in time.
    /// </summary>
    TimedOut,

    /// <summary>
    /// The key was not tried, since the client's address presented too many wrong ones lately.
    /// </summary>
    Throttled
}
