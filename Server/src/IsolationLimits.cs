namespace Markwardt.AutoRemote.Server;

/// <summary>
/// How an isolated workspace's virtual machine is sized and fenced in.
/// </summary>
internal sealed record IsolationLimits
{
    /// <summary>
    /// Gets the image the virtual machine is made from.
    /// </summary>
    public string Image { get; init; } = "images:ubuntu/24.04";

    /// <summary>
    /// Gets the number of processors.
    /// </summary>
    public int Cpus { get; init; } = 4;

    /// <summary>
    /// Gets the memory limit, in Incus notation.
    /// </summary>
    public string Memory { get; init; } = "8GiB";

    /// <summary>
    /// Gets the size of the virtual machine's own disk, in Incus notation.
    /// </summary>
    public string Disk { get; init; } = "40GiB";

    /// <summary>
    /// Gets the name of the network bridge that holds only isolated workspaces.
    /// </summary>
    public string Bridge { get; init; } = "armbr0";

    /// <summary>
    /// Gets the address of the bridge, whose subnet the virtual machines live in.
    /// </summary>
    public string BridgeAddress { get; init; } = "10.77.0.1/24";
}
