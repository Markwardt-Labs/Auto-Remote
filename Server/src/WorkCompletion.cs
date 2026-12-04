namespace Markwardt.AutoRemote.Server;

/// <summary>
/// What the AI's work tells as it goes, and what it asks to be told.
/// </summary>
internal interface IWorkCompletion
{
    /// <summary>
    /// Takes note that the AI took up work that was not under way, which is the work that was expected, work that waited to go on, or else a message of its own.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="text">What the AI was sent, or <see langword="null" /> for work it started by itself.</param>
    void Began(Guid id, string? text);

    /// <summary>
    /// Gets what is added to what the AI is sent as new work, which the chat does not show: what did not end well since its last turn, and whether the work is unattended.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="text">What it is sent.</param>
    /// <returns>The addition, or <see langword="null" />.</returns>
    string? Brief(Guid id, string text);

    /// <summary>
    /// Takes note that a message joined the work under way.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="text">The message.</param>
    void Joined(Guid id, string text);

    /// <summary>
    /// Takes note that the AI stopped working, which has to be told before the workspace is ready again.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="result">How the work ended.</param>
    /// <returns><see langword="true" /> if the workspace was taken straight on into <see cref="WorkspaceState.Managing" /> to commit its changes, so it must not be made ready.</returns>
    bool Complete(Guid id, WorkResult result);

    /// <summary>
    /// Checks whether the changes of a workspace are being committed after its work, which no other work starts before.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <returns><see langword="true" /> if they are.</returns>
    bool IsCommitting(Guid id);

    /// <summary>
    /// Takes note that work which took a ready workspace never started, so what was turned on for it goes off again. Work that is still to be committed stays so.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    void Abort(Guid id);

    /// <summary>
    /// Gives up on the work under way or waiting, which the user cancelled: nothing is committed, and what runs by itself is stopped until the user resumes it.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <returns>A task that completes once that is done.</returns>
    Task Abandon(Guid id);

    /// <summary>
    /// Takes back waiting work that could not start, to try it again later.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="text">The work that could not start.</param>
    /// <param name="error">Why it could not start.</param>
    /// <returns><see langword="true" /> if it is tried again, so its text does not need to be kept otherwise.</returns>
    bool TakeBack(Guid id, string text, string error);

    /// <summary>
    /// Takes the AI's word that it cannot finish the work under way. While that work is paused at the usage limit it does not count, since the work goes on when it is resumed.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="reason">Why.</param>
    /// <returns>What the AI is told.</returns>
    string Unfinished(Guid id, string reason);
}
