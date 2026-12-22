namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class ChangesTests
{
    public ChangesTests()
    {
        events.Setup(x => x.Subscribe(It.IsAny<Action<RemoteEvent>>())).Callback<Action<RemoteEvent>>(handler => heard = handler).Returns(Mock.Of<IDisposable>());
        changes = new Changes(workspaces.Object, sideSessions.Object, repository.Object, git.Object, versioning.Object, activity.Object, events.Object, _ => Task.CompletedTask);
    }

    private readonly Mock<IWorkspaceManager> workspaces = new();

    private readonly Mock<ISideSessions> sideSessions = new();

    private readonly Mock<ISideSessionRepository> repository = new();

    private readonly Mock<IGitService> git = new();

    private readonly Mock<IWorkspaceVersioning> versioning = new();

    private readonly Mock<IWorkspaceActivity> activity = new();

    private readonly Mock<IEventHub> events = new();

    private readonly Guid mainId = Guid.NewGuid();

    private readonly Guid changeId = Guid.NewGuid();

    private readonly Changes changes;

    private Action<RemoteEvent>? heard;

    private StoredSideSession Change(bool complete = false, bool merging = false) => new() { ParentId = mainId, Name = "change", Service = AiService.ClaudeCode, State = SideSessionState.Ready, StartedFrom = SideSessionStart.Commit, Root = "/sessions", Folder = "/sessions/change", Title = "Add login", IsComplete = complete, IsMerging = merging };

    private void Main(TrackingMode tracking) => workspaces.Setup(x => x.Get(mainId, It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceInfo { Id = mainId, Folder = "/work", Tracking = tracking });

    [Fact]
    public async Task SetTracking_RefusesASideSession()
    {
        workspaces.Setup(x => x.Get(changeId, It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceInfo { Id = changeId, Folder = "/sessions/change", Side = new SideSession { ParentId = mainId, Name = "change" } });

        await Assert.ThrowsAsync<RequestException>(() => changes.SetTracking(changeId, TrackingMode.Simple, CancellationToken.None));
    }

    [Fact]
    public async Task SetTracking_SetsNoneWithoutTouchingGit()
    {
        Main(TrackingMode.Full);

        await changes.SetTracking(mainId, TrackingMode.None, CancellationToken.None);

        workspaces.Verify(x => x.SetTracking(mainId, TrackingMode.None, It.IsAny<CancellationToken>()), Times.Once);
        git.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Start_RefusesAWorkspaceThatIsNotTrackedSimply()
    {
        Main(TrackingMode.Full);

        await Assert.ThrowsAsync<RequestException>(() => changes.Start(mainId, "Add login", new Contributor(), CancellationToken.None));
    }

    [Fact]
    public async Task Merge_RefusesAChangeThatIsNotComplete()
    {
        workspaces.Setup(x => x.GetSide(changeId)).Returns(Change());

        await Assert.ThrowsAsync<RequestException>(() => changes.Merge(changeId, CancellationToken.None));
    }

    [Fact]
    public async Task SetComplete_RefusesAChangeThatIsWorking()
    {
        workspaces.Setup(x => x.GetSide(changeId)).Returns(Change());
        activity.Setup(x => x.Get(changeId)).Returns(WorkspaceState.Working);

        await Assert.ThrowsAsync<RequestException>(() => changes.SetComplete(changeId, true, true, true, CancellationToken.None));
    }

    [Fact]
    public async Task SetComplete_RefusesAChangeThatIsBeingMerged()
    {
        workspaces.Setup(x => x.GetSide(changeId)).Returns(Change(true, true));

        await Assert.ThrowsAsync<RequestException>(() => changes.SetComplete(changeId, false, true, true, CancellationToken.None));
    }

    [Fact]
    public async Task ACompleteChangeThatStartsWorkingIsMarkedIncomplete()
    {
        workspaces.Setup(x => x.GetSide(changeId)).Returns(Change(true));
        TaskCompletionSource updated = new();
        workspaces.Setup(x => x.UpdateSide(changeId, It.IsAny<Func<StoredSideSession, StoredSideSession>>())).Callback<Guid, Func<StoredSideSession, StoredSideSession>>((_, change) =>
        {
            Assert.False(change(Change(true)).IsComplete);
            updated.SetResult();
        }).ReturnsAsync(Change());

        heard!(new RemoteEvent { Kind = RemoteEventKind.StateChanged, WorkspaceId = changeId, State = WorkspaceState.Working });

        await updated.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Theory]
    [InlineData(AutoMergeMode.Off, true, true, false)]
    [InlineData(AutoMergeMode.Off, false, true, false)]
    [InlineData(AutoMergeMode.Owner, true, true, true)]
    [InlineData(AutoMergeMode.Owner, false, true, false)]
    [InlineData(AutoMergeMode.On, true, true, true)]
    [InlineData(AutoMergeMode.On, false, true, true)]
    [InlineData(AutoMergeMode.On, false, false, false)]
    public async Task SetComplete_MarksTheChangeForMergeAccordingToAutoMergeAndWhoMarksIt(AutoMergeMode mode, bool isOwner, bool mayMerge, bool merged)
    {
        workspaces.Setup(x => x.GetSide(changeId)).Returns(() => Change(true));
        workspaces.Setup(x => x.Get(mainId, It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceInfo { Id = mainId, Folder = "/work", Tracking = TrackingMode.Simple, AutoMerge = mode });
        workspaces.Setup(x => x.Get(changeId, It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceInfo { Id = changeId, Folder = "/sessions/change" });
        workspaces.Setup(x => x.List(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [], Sessions = [] });
        activity.Setup(x => x.Get(changeId)).Returns(WorkspaceState.Ready);

        await changes.SetComplete(changeId, true, isOwner, mayMerge, CancellationToken.None);

        workspaces.Verify(x => x.UpdateSide(changeId, It.Is<Func<StoredSideSession, StoredSideSession>>(change => change(Change(true)).IsMerging)), merged ? Times.Once() : Times.Never());
    }

    [Fact]
    public async Task SetTracking_RefusesLeavingSimpleWhileChangesArePending()
    {
        Main(TrackingMode.Simple);
        workspaces.Setup(x => x.Sides(mainId)).Returns([(changeId, Change())]);

        await Assert.ThrowsAsync<RequestException>(() => changes.SetTracking(mainId, TrackingMode.Full, CancellationToken.None));
        workspaces.Verify(x => x.SetTracking(It.IsAny<Guid>(), It.IsAny<TrackingMode>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task SetTracking_RefusesSimpleWhileTheWorkspaceHasUncommittedChanges()
    {
        Main(TrackingMode.Full);
        git.Setup(x => x.Run("/work", It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>())).ReturnsAsync(new GitOutput(0, "x\n", string.Empty));
        git.Setup(x => x.Status("/work", It.IsAny<CancellationToken>())).ReturnsAsync(new GitStatus { IsRepo = true, Branch = "main" });
        git.Setup(x => x.HasChangesToCommit("/work", It.IsAny<CancellationToken>())).ReturnsAsync(true);

        await Assert.ThrowsAsync<RequestException>(() => changes.SetTracking(mainId, TrackingMode.Simple, CancellationToken.None));
        workspaces.Verify(x => x.SetTracking(It.IsAny<Guid>(), It.IsAny<TrackingMode>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Merge_RefusesWhileTheWorkspaceHasChangesThatAreNoChange()
    {
        workspaces.Setup(x => x.GetSide(changeId)).Returns(Change(true));
        Main(TrackingMode.Simple);
        git.Setup(x => x.HasChangesToCommit("/work", It.IsAny<CancellationToken>())).ReturnsAsync(true);

        await Assert.ThrowsAsync<RequestException>(() => changes.Merge(changeId, CancellationToken.None));
        workspaces.Verify(x => x.UpdateSide(changeId, It.IsAny<Func<StoredSideSession, StoredSideSession>>()), Times.Never);
    }
}
