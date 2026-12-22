namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Where work for a workspace comes from, which decides its place in the queue of the local AI.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
internal enum WorkSource
{
    /// <summary>
    /// The user of this server, or this server itself on the user's behalf.
    /// </summary>
    Direct,

    /// <summary>
    /// A run of a loop of the user, which counts as direct work but ends with the loop.
    /// </summary>
    Loop,

    /// <summary>
    /// The request to integrate a side session, which goes before a loop's next prompt and goes along with other work that waits.
    /// </summary>
    Integration
}
