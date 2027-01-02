namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class ResumeOptionsViewModelTests
{
    private readonly Mock<IServerConnection> connection = new();

    private readonly Guid workspaceId = Guid.NewGuid();

    private readonly RunChoice current = new() { Model = "opus", Version = "5.5", Effort = "high" };

    private readonly List<RunChoice?> resumed = [];

    private readonly ResumeOptionsViewModel options;

    public ResumeOptionsViewModelTests()
    {
        connection.Setup(x => x.GetWorkspaceSettings(workspaceId, It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceSettings { Model = "opus", ModelVersion = "5.5", Effort = "high" });
        connection.Setup(x => x.ListModels(null, workspaceId, It.IsAny<CancellationToken>())).ReturnsAsync(new TestModels().Of(AiService.ClaudeCode, current));
        options = new ResumeOptionsViewModel(connection.Object, workspaceId, run =>
        {
            resumed.Add(run);
            return Task.CompletedTask;
        });
    }

    private async Task Until(Func<bool> condition)
    {
        for (int attempt = 0; attempt < 250 && !condition(); attempt++)
        {
            await Task.Delay(20);
        }

        Assert.True(condition());
    }

    private async Task Open()
    {
        options.OpenCommand.Execute(null);
        await Until(() => options.Run.Models.Count > 1);
    }

    [Fact]
    public async Task Opening_ShowsTheModelVersionAndEffortOfTheSettings()
    {
        Assert.False(options.ResumeCommand.CanExecute(null));

        await Open();

        Assert.Equal((true, current, "Opus", "5.5", "high"), (options.IsOpen, options.Run.Choice, options.Run.SelectedModel!.Name, options.Run.SelectedVersion!.Name, options.Run.SelectedEffort!.Value));
        Assert.Equal(["Fable", "Opus", "Sonnet", "Haiku"], options.Run.Models.Select(model => model.Name));
        Assert.True(options.ResumeCommand.CanExecute(null));
        Assert.Empty(resumed);
    }

    [Fact]
    public async Task Resuming_WithWhatTheSettingsSayResumesPlainly()
    {
        await Open();
        options.Run.SelectedEffort = options.Run.Efforts.Single(effort => effort.Value == "low");
        options.Run.SelectedEffort = options.Run.Efforts.Single(effort => effort.Value == "high");

        options.ResumeCommand.Execute(null);

        Assert.Equal([null], resumed);
        Assert.False(options.IsOpen);
    }

    [Fact]
    public async Task Resuming_WithAnotherChoiceResumesWithIt()
    {
        await Open();
        options.Run.SelectedModel = options.Run.Models.Single(model => model.Name == "Fable");
        options.Run.SelectedEffort = options.Run.Efforts.Single(effort => effort.Value == "low");

        options.ResumeCommand.Execute(null);

        Assert.Equal([new RunChoice { Model = "fable", Effort = "low" }], resumed);
        Assert.False(options.IsOpen);
    }

    [Fact]
    public async Task Cancelling_ResumesNothingAndOpeningAgainStartsFromTheSettings()
    {
        await Open();
        options.Run.SelectedModel = options.Run.Models.Single(model => model.Name == "Fable");

        options.CancelCommand.Execute(null);

        Assert.False(options.IsOpen);
        Assert.Empty(resumed);

        await Open();
        await Until(() => options.Run.Choice == current);
    }

    [Fact]
    public async Task SettingsThatCannotBeRead_ShowWhyAndLeaveNothingToResumeWith()
    {
        connection.Setup(x => x.GetWorkspaceSettings(workspaceId, It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("gone"));

        options.OpenCommand.Execute(null);
        await Until(() => options.HasError);

        Assert.Equal((true, "gone", false), (options.IsOpen, options.Error, options.ResumeCommand.CanExecute(null)));
    }

    [Fact]
    public async Task ASlowAnswer_IsNotTakenForThePanelThatWasOpenedAgain()
    {
        TaskCompletionSource<WorkspaceSettings> slow = new();
        connection.SetupSequence(x => x.GetWorkspaceSettings(workspaceId, It.IsAny<CancellationToken>()))
            .Returns(slow.Task)
            .ReturnsAsync(new WorkspaceSettings { Model = "opus", ModelVersion = "5.5", Effort = "high" });
        options.OpenCommand.Execute(null);
        options.CancelCommand.Execute(null);
        await Open();

        slow.SetResult(new WorkspaceSettings { Model = "haiku" });
        await Task.Delay(50);

        Assert.Equal(current, options.Run.Choice);
    }
}
