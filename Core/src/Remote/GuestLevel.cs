namespace Markwardt.AutoRemote;

/// <summary>
/// What a guest key allows in a workspace tracked in <see cref="TrackingMode.Simple" />, from the least to the most. Each level does what the ones before it do.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GuestLevel
{
    /// <summary>
    /// Creates changes and comments on them, in the tracker only.
    /// </summary>
    Reporter,

    /// <summary>
    /// Also gives the AI work, pauses and stops it, marks changes complete, has them merged, and may use the full interface.
    /// </summary>
    Developer,

    /// <summary>
    /// Also makes, changes and revokes the guest keys below this level.
    /// </summary>
    Manager,

    /// <summary>
    /// Also edits the settings of the workspace.
    /// </summary>
    Admin
}
