namespace Markwardt.AutoRemote.Server;

/// <summary>
/// How a change of the Ollama service ended.
/// </summary>
internal enum RootOutcome
{
    /// <summary>
    /// The change was made.
    /// </summary>
    Done,

    /// <summary>
    /// <c>sudo</c> did not accept the password.
    /// </summary>
    WrongPassword,

    /// <summary>
    /// The user may not use <c>sudo</c>, or <c>sudo</c> is not installed.
    /// </summary>
    NotAllowed,

    /// <summary>
    /// The change failed for another reason, which the result says.
    /// </summary>
    Failed
}
