namespace Markwardt.AutoRemote;

/// <summary>
/// Which pending changes of a workspace tracked in simple mode are marked to be merged as soon as they are marked complete.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AutoMergeMode
{
    /// <summary>
    /// None: a complete change waits for its merge to be asked for.
    /// </summary>
    Off,

    /// <summary>
    /// A change the owner marks complete. One a guest marks complete waits, whether or not the guest may merge.
    /// </summary>
    Owner,

    /// <summary>
    /// Every change, including one marked complete by a guest who may not merge.
    /// </summary>
    On
}
