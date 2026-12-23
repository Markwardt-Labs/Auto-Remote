namespace Markwardt.AutoRemote;

/// <summary>
/// What someone without an account may do with the changes of a workspace tracked in managed mode.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AnonymousAccess
{
    /// <summary>
    /// Nothing is shown without an account.
    /// </summary>
    Disallowed,

    /// <summary>
    /// The changes and their discussions are read only.
    /// </summary>
    View,

    /// <summary>
    /// Changes are also reported, commented on, and the first prompt of one's own change written.
    /// </summary>
    Create
}
