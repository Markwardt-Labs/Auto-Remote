namespace Markwardt.AutoRemote.Client;

/// <summary>
/// What Send Options does with what is submitted.
/// </summary>
internal enum SubmitMode
{
    /// <summary>
    /// It is given to the AI at once, joining work that is under way.
    /// </summary>
    Send,

    /// <summary>
    /// It is queued behind the current work.
    /// </summary>
    Queue,

    /// <summary>
    /// It is asked in a hidden session whose answer is added to the chat.
    /// </summary>
    Speculate,

    /// <summary>
    /// It is kept as a draft.
    /// </summary>
    Draft,

    /// <summary>
    /// It starts a side session, or a task delegated to a paired server.
    /// </summary>
    Fork
}
