namespace Markwardt.AutoRemote.Tests.Integration;

public sealed class IsolationSetupMachineTests
{
    private readonly string? command = Environment.GetEnvironmentVariable("AUTO_REMOTE_INCUS");

    [IncusFact]
    public async Task Configure_OnAMachineThatIsAlreadySetUpChangesNothingAndStaysReady()
    {
        string data = Path.Combine(Path.GetTempPath(), "autoremote-setup-" + Guid.NewGuid().ToString("N"));
        CommandRunner runner = new();
        Isolation isolation = new(config => new Incus(runner, new IsolationLimits(), config.IncusCommand), runner, Mock.Of<ILog>());
        ServerConfig config = new() { Key = "k", DataFolder = data, IncusCommand = command! };
        isolation.Open(config);
        IsolationConfigurator configurator = new(runner, isolation, new SetupPlan(), new SystemInfo());
        configurator.Open(config);

        try
        {
            IsolationSetup before = await configurator.Diagnose(CancellationToken.None);
            IsolationSetup instructions = await configurator.Instructions(CancellationToken.None);
            IsolationSetup after = await configurator.Configure(CancellationToken.None);

            Assert.True(before.IsSupported);
            Assert.Contains("admin init --minimal", instructions.Output, StringComparison.Ordinal);
            Assert.Null(after.ManualCommand);
            Assert.Contains("Isolation is configured.", after.Output, StringComparison.Ordinal);
            Assert.True(after.IsReady, string.Join("; ", after.Checks.Where(check => !check.IsMet).Select(check => $"{check.Name}: {check.Detail}")));
        }
        finally
        {
            isolation.Dispose();
            Directory.Delete(data, true);
        }
    }
}
