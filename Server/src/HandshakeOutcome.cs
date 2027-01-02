namespace Markwardt.AutoRemote.Server;

/// <summary>
/// How a handshake ended.
/// </summary>
internal enum HandshakeOutcome
{
    /// <summary>
    /// The access key was right.
    /// </summary>
    Accepted,

    /// <summary>
    /// The access key was wrong.
    /// </summary>
    WrongKey,

    /// <summary>
    /// The client sent something that is not a handshake.
    /// </summary>
    Invalid,

    /// <summary>
    /// No handshake line came in time.
    /// </summary>
    TimedOut,

    /// <summary>
    /// The address presented too many wrong keys.
    /// </summary>
    Throttled
}
