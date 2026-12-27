namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class ProcessStartInfoTests
{
    [Fact]
    public void Apart_RunsTheProgramInASessionOfItsOwnBelowAShell()
    {
        ProcessStartInfo start = new("git", ["log", "-1"]);

        ProcessStartInfo apart = start.Apart();

        Assert.Same(start, apart);
        Assert.Equal(OperatingSystem.IsLinux() ? "/bin/sh" : "git", apart.FileName);
        Assert.Equal(OperatingSystem.IsLinux() ? ["-c", "setsid \"$@\"; exit $?", "sh", "git", "log", "-1"] : ["log", "-1"], apart.ArgumentList);
    }
}
