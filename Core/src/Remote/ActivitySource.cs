namespace Markwardt.AutoRemote;

/// <summary>
/// What started a piece of work, or what an entry of the activity that is no work says happened.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ActivitySource
{
    /// <summary>
    /// A message sent to the AI.
    /// </summary>
    Send,

    /// <summary>
    /// A queued input.
    /// </summary>
    Queue,

    /// <summary>
    /// A run of a loop.
    /// </summary>
    Loop,

    /// <summary>
    /// Bringing in the work of side sessions or delegated tasks.
    /// </summary>
    BringIn,

    /// <summary>
    /// The results of tasks the AI delegated.
    /// </summary>
    DelegatedResults,

    /// <summary>
    /// No work: what runs by itself was paused automatically.
    /// </summary>
    Pause,

    /// <summary>
    /// No work: what was paused went on, or work was sent again.
    /// </summary>
    Resume,

    /// <summary>
    /// No work: the user paused the workspace.
    /// </summary>
    UserPause,

    /// <summary>
    /// No work: the user resumed what they paused.
    /// </summary>
    UserResume,

    /// <summary>
    /// No AI work: someone did something with git.
    /// </summary>
    Git,

    /// <summary>
    /// No AI work: someone ran or stopped a script.
    /// </summary>
    Script,

    /// <summary>
    /// No AI work: someone stopped or cancelled something.
    /// </summary>
    Stop,

    /// <summary>
    /// No AI work: someone did something to a side session, a change or the workspace's machine.
    /// </summary>
    Action
}
