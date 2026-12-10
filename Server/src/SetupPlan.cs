namespace Markwardt.AutoRemote.Server;

/// <summary>
/// Works out which distribution family a computer belongs to and writes the shell script that installs and configures what isolated workspaces need on it.
/// </summary>
internal interface ISetupPlan
{
    /// <summary>
    /// Recognizes the family of a distribution from the text of its <c>/etc/os-release</c>.
    /// </summary>
    /// <param name="osRelease">The file's text.</param>
    /// <returns>The family, or <see langword="null" /> when it is not one that can be configured.</returns>
    SetupFamily? FamilyOf(string osRelease);

    /// <summary>
    /// Writes the script that sets a computer up.
    /// </summary>
    /// <param name="family">The distribution family.</param>
    /// <param name="user">The user the server runs as, who gets access to Incus.</param>
    /// <param name="architecture">The processor architecture as <c>uname -m</c> names it.</param>
    /// <param name="firewall">The firewall in use.</param>
    /// <param name="incusCommand">The Incus command.</param>
    /// <returns>The script.</returns>
    string Script(SetupFamily family, string user, string architecture, SetupFirewall firewall, string incusCommand);
}

/// <inheritdoc />
internal sealed class SetupPlan : ISetupPlan
{
    private readonly string bridge = "armbr0";

    /// <inheritdoc />
    public SetupFamily? FamilyOf(string osRelease)
    {
        HashSet<string> names = [];

        foreach (string line in osRelease.Split('\n'))
        {
            string[] parts = line.Split('=', 2);

            if (parts.Length == 2 && parts[0].Trim() is "ID" or "ID_LIKE")
            {
                foreach (string name in parts[1].Trim().Trim('"').Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    names.Add(name.ToLowerInvariant());
                }
            }
        }

        if (names.Overlaps(["debian", "ubuntu"]))
        {
            return SetupFamily.Debian;
        }

        if (names.Overlaps(["fedora", "rhel", "centos"]))
        {
            return SetupFamily.RedHat;
        }

        return names.Overlaps(["arch"]) ? SetupFamily.Arch : null;
    }

    /// <inheritdoc />
    public string Script(SetupFamily family, string user, string architecture, SetupFirewall firewall, string incusCommand)
    {
        bool arm = architecture is "aarch64" or "arm64";
        StringBuilder script = new();
        script.AppendLine("set -eu");
        script.AppendLine(family switch
        {
            SetupFamily.Debian => $"export DEBIAN_FRONTEND=noninteractive\napt-get update -qq\napt-cache show incus >/dev/null 2>&1 || {{ echo 'This release has no incus package. Add the Zabbly repository (https://github.com/zabbly/incus) and configure again.'; exit 1; }}\napt-get install -y incus {(arm ? "qemu-system-arm" : "qemu-system-x86")} ovmf sshfs",
            SetupFamily.RedHat => "dnf info incus >/dev/null 2>&1 || { echo 'This system has no incus package. Fedora has it; RHEL based systems need Incus from a third party repository (see https://linuxcontainers.org/incus/docs/main/installing/). Install it, then configure again.'; exit 1; }\ndnf install -y incus qemu-kvm edk2-ovmf fuse-sshfs",
            _ => "pacman -Sy --noconfirm --needed incus qemu-base edk2-ovmf sshfs"
        });
        script.AppendLine("grep -q '^root:' /etc/subuid 2>/dev/null || echo 'root:1000000:1000000000' >> /etc/subuid");
        script.AppendLine("grep -q '^root:' /etc/subgid 2>/dev/null || echo 'root:1000000:1000000000' >> /etc/subgid");
        script.AppendLine("getent group incus-admin >/dev/null || groupadd incus-admin");
        script.AppendLine($"usermod -aG incus-admin '{user.Replace("'", "'\\''")}'");
        script.AppendLine("systemctl enable --now incus.socket || true");
        script.AppendLine("systemctl enable --now incus.service || true");
        script.AppendLine($"[ -n \"$({incusCommand} storage list -f csv 2>/dev/null)\" ] || {incusCommand} admin init --minimal");

        switch (firewall)
        {
            case SetupFirewall.Ufw:
                script.AppendLine($"ufw allow in on {bridge} to any port 67 proto udp");
                script.AppendLine($"ufw allow in on {bridge} to any port 53");
                script.AppendLine($"ufw route allow in on {bridge}");
                script.AppendLine($"ufw route allow out on {bridge}");
                break;
            case SetupFirewall.Firewalld:
                script.AppendLine($"firewall-cmd --permanent --get-zones | grep -qw {bridge} || firewall-cmd --permanent --new-zone={bridge}");
                script.AppendLine($"firewall-cmd --permanent --zone={bridge} --add-service=dhcp --add-service=dns");
                script.AppendLine($"firewall-cmd --permanent --zone={bridge} --add-interface={bridge}");
                script.AppendLine($"firewall-cmd --permanent --get-policies | grep -qw {bridge} || firewall-cmd --permanent --new-policy={bridge}");
                script.AppendLine($"firewall-cmd --permanent --policy={bridge} --add-ingress-zone={bridge}");
                script.AppendLine($"firewall-cmd --permanent --policy={bridge} --add-egress-zone=ANY");
                script.AppendLine($"firewall-cmd --permanent --policy={bridge} --set-target=ACCEPT");
                script.AppendLine("firewall-cmd --reload");
                break;
        }

        script.AppendLine("echo 'Isolation is configured.'");
        return script.ToString();
    }
}
