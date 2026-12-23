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
    /// The access key, guest key or session was wrong.
    /// </summary>
    WrongKey,

    /// <summary>
    /// The client sent something that is not a handshake.
    /// </summary>
    Invalid,

    /// <summary>
    /// A guest key was accepted.
    /// </summary>
    Guest,

    /// <summary>
    /// An account was signed in to.
    /// </summary>
    Member,

    /// <summary>
    /// Someone was taken without an account.
    /// </summary>
    Anonymous,

    /// <summary>
    /// A workspace link was not opened, for the reason told.
    /// </summary>
    Refused,

    /// <summary>
    /// The account waits for approval and nothing is shown without one.
    /// </summary>
    Pending,

    /// <summary>
    /// The client was told what a workspace link offers.
    /// </summary>
    Asked,

    /// <summary>
    /// No handshake line came in time.
    /// </summary>
    TimedOut,

    /// <summary>
    /// The address presented too many wrong keys.
    /// </summary>
    Throttled
}
