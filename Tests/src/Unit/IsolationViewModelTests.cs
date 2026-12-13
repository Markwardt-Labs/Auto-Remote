namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class IsolationViewModelTests
{
    private readonly Mock<IServerConnection> connection = new();

    private readonly Guid workspaceId = Guid.NewGuid();

    private readonly IsolationViewModel model;

    public IsolationViewModelTests() => model = new IsolationViewModel(connection.Object, workspaceId);

    private async Task Run(AsyncCommand command, object? parameter = null)
    {
        command.Execute(parameter);

        for (int attempt = 0; attempt < 250 && !command.CanExecute(null); attempt++)
        {
            await Task.Delay(20);
        }
    }

    [Fact]
    public async Task Load_ShowsTheNoticeWhenTheServerCannotIsolateAndOffersNothing()
    {
        connection.Setup(x => x.GetIsolation(workspaceId, It.IsAny<CancellationToken>())).ReturnsAsync(new IsolationStatus { Available = false, Notice = "Incus is not installed." });

        await model.Load();

        Assert.True(model.HasNotice);
        Assert.False(model.CanMake);
    }

    [Fact]
    public async Task MakeIsolated_AsksFirstThenReloadsTheState()
    {
        connection.SetupSequence(x => x.GetIsolation(workspaceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IsolationStatus { Available = true })
            .ReturnsAsync(new IsolationStatus { Available = true, IsIsolated = true, Snapshots = ["clean"] });
        connection.Setup(x => x.MakeIsolated(workspaceId, It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceInfo { Id = workspaceId, Folder = "/work", IsIsolated = true });
        await model.Load();

        int told = 0;
        model.Isolated += () => told++;

        Assert.True(model.CanMake);
        await Run(model.MakeCommand);

        Assert.Equal(("Make this workspace isolated?", "Make Isolated"), (model.Warning, model.ConfirmText));
        Assert.True(model.HasWarningDetail);
        connection.Verify(x => x.MakeIsolated(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        await Run(model.ConfirmCommand);

        Assert.Equal(1, told);

        Assert.True(model.IsIsolated);
        Assert.False(model.CanMake);
        Assert.Equal("clean", Assert.Single(model.Snapshots));
    }

    [Fact]
    public async Task Snapshots_AreTakenResetAndDeleted()
    {
        connection.Setup(x => x.CreateSnapshot(workspaceId, "one", It.IsAny<CancellationToken>())).ReturnsAsync(new IsolationStatus { Available = true, IsIsolated = true, Snapshots = ["one"] });
        connection.Setup(x => x.ResetToSnapshot(workspaceId, "one", It.IsAny<CancellationToken>())).ReturnsAsync(new IsolationStatus { Available = true, IsIsolated = true, Snapshots = ["one"] });
        connection.Setup(x => x.DeleteSnapshot(workspaceId, "one", It.IsAny<CancellationToken>())).ReturnsAsync(new IsolationStatus { Available = true, IsIsolated = true });
        model.SnapshotName = " one ";

        await Run(model.SnapshotCommand);
        await Run(model.ResetCommand, "one");

        Assert.True(model.HasWarning);
        connection.Verify(x => x.ResetToSnapshot(workspaceId, "one", It.IsAny<CancellationToken>()), Times.Never);
        await Run(model.ConfirmCommand);

        Assert.False(model.HasWarning);
        Assert.Equal("one", Assert.Single(model.Snapshots));
        Assert.Equal(string.Empty, model.SnapshotName);

        await Run(model.DeleteCommand, "one");
        await Run(model.DeclineCommand);
        await Run(model.ConfirmCommand);

        Assert.Single(model.Snapshots);
        await Run(model.DeleteCommand, "one");
        await Run(model.ConfirmCommand);

        Assert.Empty(model.Snapshots);
        connection.Verify(x => x.ResetToSnapshot(workspaceId, "one", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task SaveCredential_SendsTheLoginAndClearsTheToken()
    {
        model.GitHost = " github.com ";
        model.GitUser = "ada";
        model.GitSecret = "token";

        await Run(model.SaveCredentialCommand);

        connection.Verify(x => x.SetGitCredential(workspaceId, "github.com", "ada", "token", It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(string.Empty, model.GitSecret);
    }

    [Fact]
    public async Task SaveCredential_NeedsEveryField()
    {
        model.GitHost = "github.com";

        await Run(model.SaveCredentialCommand);

        Assert.True(model.HasError);
        connection.Verify(x => x.SetGitCredential(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
