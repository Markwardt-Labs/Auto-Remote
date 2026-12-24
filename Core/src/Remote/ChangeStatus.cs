namespace Markwardt.AutoRemote;

/// <summary>
/// Where a change of the tracker stands.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ChangeStatus
{
    /// <summary>
    /// Nothing of it has been sent to the AI.
    /// </summary>
    Open,

    /// <summary>
    /// The AI works on it, or is about to.
    /// </summary>
    Working,

    /// <summary>
    /// A loop repeats work on it, whether a run is under way or the next one is waited for.
    /// </summary>
    Looping,

    /// <summary>
    /// Its work was paused or stopped, or paused after an error.
    /// </summary>
    Paused,

    /// <summary>
    /// The AI is done with what it was sent, and the change is not marked complete.
    /// </summary>
    Ready,

    /// <summary>
    /// Marked complete and not merged.
    /// </summary>
    Complete,

    /// <summary>
    /// Being merged.
    /// </summary>
    Merging,

    /// <summary>
    /// Merged.
    /// </summary>
    Done,

    /// <summary>
    /// Closed because it will not be done.
    /// </summary>
    Declined,

    /// <summary>
    /// Closed because another change already covers it.
    /// </summary>
    Duplicate
}
