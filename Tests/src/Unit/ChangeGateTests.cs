namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class ChangeGateTests
{
    public ChangeGateTests()
    {
        agenda.Setup(x => x.Get(changeId, It.IsAny<CancellationToken>())).ReturnsAsync(() => next);
        gate = new ChangeGate(activity.Object, prompts.Object, agenda.Object, loops.Object, guard.Object, scripts.Object);
    }

    private readonly Mock<IWorkspaceActivity> activity = new();

    private readonly Mock<IPromptService> prompts = new();

    private readonly Mock<IAgendaService> agenda = new();

    private readonly Mock<IWorkspaceLoops> loops = new();

    private readonly Mock<IWindowGuard> guard = new();

    private readonly Mock<IScriptRunner> scripts = new();

    private readonly Guid changeId = Guid.NewGuid();

    private readonly ChangeGate gate;

    private Agenda next = new() { Items = [] };

    private void Loop() => loops.Setup(x => x.Get(changeId)).Returns(new LoopInfo { Settings = new LoopSettings { Prompt = "go on" }, StartedAt = DateTimeOffset.UnixEpoch });

    private Task<RequestException> Refused(bool endsLoop = false) => Assert.ThrowsAsync<RequestException>(() => gate.RequireSettled(changeId, endsLoop, CancellationToken.None));

    [Fact]
    public async Task RequireSettled_AcceptsAChangeWithNothingUnderWayOrWaiting()
    {
        await gate.RequireSettled(changeId, false, CancellationToken.None);

        loops.Verify(x => x.Cancel(It.IsAny<Guid>()), Times.Never);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RequireSettled_RefusesAChangeThatIsWorkedOnAndKeepsItsLoop(bool endsLoop)
    {
        activity.Setup(x => x.Get(changeId)).Returns(WorkspaceState.Working);
        Loop();

        await Refused(endsLoop);

        loops.Verify(x => x.Cancel(It.IsAny<Guid>()), Times.Never);
    }

    [Fact]
    public async Task RequireSettled_RefusesALoopUnlessAskedToEndIt()
    {
        Loop();

        await Refused();
        await gate.RequireSettled(changeId, true, CancellationToken.None);

        loops.Verify(x => x.Cancel(changeId), Times.Once);
    }

    [Fact]
    public async Task RequireSettled_RefusesWorkThatWaitsForTheUsageLimit()
    {
        guard.Setup(x => x.IsPaused(changeId)).Returns(true);

        await Refused();
    }

    [Fact]
    public async Task RequireSettled_RefusesPausedAndWaitingWork()
    {
        next = new() { Items = [], IsPaused = true };
        await Refused();

        next = new() { Items = [], IsStopped = true, Error = "Out of quota." };
        await Refused();

        next = new() { Items = [new AgendaItem { Kind = AgendaKind.Queued, Title = "and then this" }] };
        Assert.Contains("and then this", (await Refused()).Message);
    }

    [Fact]
    public async Task Enter_GivesOneTurnAtATimeOnEachChange()
    {
        IDisposable first = await gate.Enter(changeId, CancellationToken.None);
        using IDisposable other = await gate.Enter(Guid.NewGuid(), CancellationToken.None);
        Task<IDisposable> second = gate.Enter(changeId, CancellationToken.None);

        Assert.False(second.IsCompleted);
        first.Dispose();
        (await second).Dispose();
    }

    [Theory]
    [InlineData(false, false, false, RemoteCommand.Prompt, false)]
    [InlineData(true, false, false, RemoteCommand.Prompt, true)]
    [InlineData(true, false, false, RemoteCommand.StartLoop, true)]
    [InlineData(true, false, false, RemoteCommand.RunScript, false)]
    [InlineData(true, false, false, RemoteCommand.DeleteSideSession, false)]
    [InlineData(true, true, false, RemoteCommand.RunScript, true)]
    [InlineData(true, true, false, RemoteCommand.DeleteSideSession, true)]
    [InlineData(true, true, false, RemoteCommand.QueueInput, true)]
    [InlineData(false, false, true, RemoteCommand.ResumeAutomation, true)]
    [InlineData(false, false, true, RemoteCommand.DeleteSideSession, false)]
    [InlineData(false, false, true, RemoteCommand.GetHistory, false)]
    public void Refusal_FollowsThePhaseOfTheChange(bool complete, bool merging, bool closed, RemoteCommand command, bool refused)
    {
        StoredSideSession side = new() { ParentId = Guid.NewGuid(), Name = "change", Service = AiService.ClaudeCode, State = SideSessionState.Ready, StartedFrom = SideSessionStart.Commit, Root = "/sessions", Folder = "/sessions/change", Title = "Add login", IsComplete = complete, IsMerging = merging, IsClosed = closed };

        Assert.Equal(refused, side.Refusal(command) is not null);
        Assert.Null((side with { Title = null }).Refusal(command));
    }
}
