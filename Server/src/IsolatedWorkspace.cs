namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Where an isolated workspace lives: its virtual machine and the folder on the server through which its files are reached.
/// </summary>
/// <param name="Instance">The name of the virtual machine.</param>
/// <param name="MountFolder">The server folder the machine's workspace folder is mounted on.</param>
internal sealed record IsolatedWorkspace(string Instance, string MountFolder);
