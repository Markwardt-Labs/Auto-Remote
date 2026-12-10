namespace Markwardt.AutoRemote.Server;

/// <summary>
/// The firewalls the setup knows how to open the isolation bridge on.
/// </summary>
internal enum SetupFirewall
{
    /// <summary>
    /// No firewall that blocks the bridge, or one the setup does not know.
    /// </summary>
    None,

    /// <summary>
    /// The Uncomplicated Firewall.
    /// </summary>
    Ufw,

    /// <summary>
    /// firewalld.
    /// </summary>
    Firewalld
}
