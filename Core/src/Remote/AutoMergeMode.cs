namespace Markwardt.AutoRemote;

/// <summary>
/// Which pending changes of a workspace tracked in managed mode are marked to be merged as soon as they are marked complete.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AutoMergeMode
{
    /// <summary>
    /// None: a complete change waits for its merge to be asked for.
    /// </summary>
    Off,

    /// <summary>
    /// A change the owner marks complete. One a guest marks complete waits.
    /// </summary>
    Owner,

    /// <summary>
    /// Every change, whoever marks it complete.
    /// </summary>
    On
}
