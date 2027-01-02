namespace Markwardt.AutoRemote;

/// <summary>
/// How the server runs the work of its local AI when more than one workspace has work. Work of the other providers never waits.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum LocalWorkMode
{
    /// <summary>
    /// One prompt of the local AI runs at a time and others wait in line, except while a tool of it waits for something else.
    /// </summary>
    Yield,

    /// <summary>
    /// Work runs side by side, as soon as it is asked for.
    /// </summary>
    Simultaneous
}
