namespace Markwardt.AutoRemote.Server;

/// <summary>
/// The phases a change goes through, which decide what it takes. Only an open one is worked on.
/// </summary>
internal enum ChangePhase
{
    /// <summary>
    /// It takes work. It is left by being marked complete or closed.
    /// </summary>
    Open,

    /// <summary>
    /// Marked complete with nothing left to do, and left by being marked incomplete, merged or closed.
    /// </summary>
    Complete,

    /// <summary>
    /// Being merged, which nothing interrupts. It ends merged, or complete again when the merge fails.
    /// </summary>
    Merging,

    /// <summary>
    /// Declined or closed as a duplicate, and left by being reopened.
    /// </summary>
    Closed
}
