namespace Markwardt.AutoRemote.Server;

/// <summary>
/// The distribution families isolation can be configured on.
/// </summary>
internal enum SetupFamily
{
    /// <summary>
    /// Debian, Ubuntu and their derivatives, which use <c>apt</c>.
    /// </summary>
    Debian,

    /// <summary>
    /// Fedora, RHEL and their relatives, which use <c>dnf</c>.
    /// </summary>
    RedHat,

    /// <summary>
    /// Arch Linux and its derivatives, which use <c>pacman</c>.
    /// </summary>
    Arch
}
