namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class SetupPlanTests
{
    private readonly SetupPlan plan = new();

    [Theory]
    [InlineData("ID=ubuntu\nID_LIKE=debian", "Debian")]
    [InlineData("ID=linuxmint\nID_LIKE=\"ubuntu debian\"", "Debian")]
    [InlineData("ID=debian", "Debian")]
    [InlineData("ID=fedora", "RedHat")]
    [InlineData("ID=\"rocky\"\nID_LIKE=\"rhel centos fedora\"", "RedHat")]
    [InlineData("ID=arch", "Arch")]
    [InlineData("ID=manjaro\nID_LIKE=arch", "Arch")]
    public void FamilyOf_RecognizesTheThreeFamilies(string osRelease, string expected) => Assert.Equal(Enum.Parse<SetupFamily>(expected), plan.FamilyOf(osRelease));

    [Theory]
    [InlineData("ID=opensuse-leap\nID_LIKE=\"suse opensuse\"")]
    [InlineData("ID=alpine")]
    [InlineData("ID=nixos")]
    [InlineData("")]
    public void FamilyOf_RefusesEverythingElse(string osRelease) => Assert.Null(plan.FamilyOf(osRelease));

    [Fact]
    public void Script_ForDebianInstallsThePackagesAndGivesTheUserAccess()
    {
        string script = plan.Script(SetupFamily.Debian, "ada", "x86_64", SetupFirewall.None, "incus");

        Assert.Contains("apt-get install -y incus qemu-system-x86 ovmf sshfs", script, StringComparison.Ordinal);
        Assert.Contains("usermod -aG incus-admin 'ada'", script, StringComparison.Ordinal);
        Assert.Contains("incus admin init --minimal", script, StringComparison.Ordinal);
        Assert.DoesNotContain("ufw", script, StringComparison.Ordinal);
        Assert.DoesNotContain("firewall-cmd", script, StringComparison.Ordinal);
    }

    [Fact]
    public void Script_ForArmUsesTheArmEmulator() => Assert.Contains("qemu-system-arm", plan.Script(SetupFamily.Debian, "ada", "aarch64", SetupFirewall.None, "incus"), StringComparison.Ordinal);

    [Fact]
    public void Script_ForRedHatAndArchUsesTheirPackageManagers()
    {
        Assert.Contains("dnf install -y incus qemu-kvm edk2-ovmf fuse-sshfs", plan.Script(SetupFamily.RedHat, "ada", "x86_64", SetupFirewall.None, "incus"), StringComparison.Ordinal);
        Assert.Contains("pacman -Sy --noconfirm --needed incus qemu-base edk2-ovmf sshfs", plan.Script(SetupFamily.Arch, "ada", "x86_64", SetupFirewall.None, "incus"), StringComparison.Ordinal);
    }

    [Fact]
    public void Script_OpensOnlyDhcpDnsAndRoutingOnTheBridgeForUfw()
    {
        string script = plan.Script(SetupFamily.Debian, "ada", "x86_64", SetupFirewall.Ufw, "incus");

        Assert.Contains("ufw allow in on armbr0 to any port 67 proto udp", script, StringComparison.Ordinal);
        Assert.Contains("ufw allow in on armbr0 to any port 53", script, StringComparison.Ordinal);
        Assert.Contains("ufw route allow in on armbr0", script, StringComparison.Ordinal);
        Assert.Contains("ufw route allow out on armbr0", script, StringComparison.Ordinal);
        Assert.DoesNotContain("ufw allow in on armbr0\n", script, StringComparison.Ordinal);
    }

    [Fact]
    public void Script_PutsTheBridgeInItsOwnFirewalldZoneForFirewalld()
    {
        string script = plan.Script(SetupFamily.RedHat, "ada", "x86_64", SetupFirewall.Firewalld, "incus");

        Assert.Contains("--new-zone=armbr0", script, StringComparison.Ordinal);
        Assert.Contains("--add-service=dhcp --add-service=dns", script, StringComparison.Ordinal);
        Assert.Contains("firewall-cmd --reload", script, StringComparison.Ordinal);
        Assert.DoesNotContain("trusted", script, StringComparison.Ordinal);
    }

    [Fact]
    public void Script_QuotesTheUserName() => Assert.Contains("usermod -aG incus-admin 'o'\\''x'", plan.Script(SetupFamily.Debian, "o'x", "x86_64", SetupFirewall.None, "incus"), StringComparison.Ordinal);
}
