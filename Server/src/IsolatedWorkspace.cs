namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Where an isolated workspace lives: its virtual machine and the folder on the server through which its files are reached.
/// </summary>
/// <param name="Instance">The name of the virtual machine.</param>
/// <param name="MountFolder">The server folder the machine's copy of the workspace appears in, which is a folder of <see cref="Root" />.</param>
internal sealed record IsolatedWorkspace(string Instance, string MountFolder)
{
    /// <summary>
    /// Gets the server folder the machine's <c>/work</c> is mounted on. The workspace is one folder of it, and its side sessions sit beside it.
    /// </summary>
    public string Root => Path.GetDirectoryName(MountFolder)!;

    /// <summary>
    /// Gets where the sessions of the workspace are kept, next to the workspace and outside it.
    /// </summary>
    public string Sessions => Path.Combine(Root, ".sessions");

    /// <summary>
    /// Gets the folder of the workspace inside the machine.
    /// </summary>
    public string Inside => "/work/" + Path.GetFileName(MountFolder);
}
