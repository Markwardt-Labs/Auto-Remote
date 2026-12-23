namespace Markwardt.AutoRemote;

/// <summary>
/// What a connection that is not the owner's may do, from the least to the most. Each level does what the ones before it do. Accounts of a workspace tracked in <see cref="TrackingMode.Managed" /> have one of them; a guest key is a Developer's.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GuestLevel
{
    /// <summary>
    /// Creates changes and comments on them, in the tracker only.
    /// </summary>
    Reporter,

    /// <summary>
    /// Also gives the AI work, pauses and stops it, marks changes complete, has them merged, and may use the normal view.
    /// </summary>
    Developer,

    /// <summary>
    /// Also manages the accounts below this level and the invite links.
    /// </summary>
    Manager,

    /// <summary>
    /// Also edits the settings of the workspace and who gets in without being invited.
    /// </summary>
    Admin
}
