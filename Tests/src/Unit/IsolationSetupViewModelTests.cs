namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class IsolationSetupViewModelTests
{
    private readonly Mock<IServerConnection> connection = new();

    private readonly IsolationSetupViewModel model;

    public IsolationSetupViewModelTests() => model = new IsolationSetupViewModel(connection.Object);

    private IsolationSetup Setup(string? output = null, string? manual = null) => new() { IsSupported = true, IsReady = false, Family = "Debian", Output = output, ManualCommand = manual, Checks = [new SetupCheck { Name = "Incus", IsMet = false, Detail = "Not installed." }, new SetupCheck { Name = "sshfs", IsMet = true }] };

    private async Task Run(AsyncCommand command)
    {
        command.Execute(null);

        for (int attempt = 0; attempt < 250 && !command.CanExecute(null); attempt++)
        {
            await Task.Delay(20);
        }
    }

    [Fact]
    public async Task Load_ListsTheChecksWithMarks()
    {
        connection.Setup(x => x.GetIsolationSetup(It.IsAny<CancellationToken>())).ReturnsAsync(Setup());

        await model.Load();

        Assert.Equal(["✗ Incus: Not installed.", "✓ sshfs"], model.Checks.Select(row => row.Summary));
        Assert.True(model.IsSupported);
    }

    [Fact]
    public async Task Configure_ShowsTheOutput()
    {
        connection.Setup(x => x.ConfigureIsolation(It.IsAny<CancellationToken>())).ReturnsAsync(Setup("done"));

        await Run(model.ConfigureCommand);

        Assert.Equal("done", model.Output);
        Assert.False(model.HasManualCommand);
    }

    [Fact]
    public async Task ManualSteps_ShowTheScriptAndTheCommand()
    {
        connection.Setup(x => x.GetIsolationInstructions(It.IsAny<CancellationToken>())).ReturnsAsync(Setup("apt-get install", "sudo sh '/x.sh'"));

        await Run(model.InstructionsCommand);

        Assert.Equal("sudo sh '/x.sh'", model.ManualCommand);
        Assert.Equal("apt-get install", model.Output);
        connection.Verify(x => x.ConfigureIsolation(It.IsAny<CancellationToken>()), Times.Never);
    }
}
