namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class RequestRecordsTests
{
    private readonly Guid id = Guid.NewGuid();

    private readonly Contributor owner = new();

    private readonly Mock<IActivityLog> journal = new();

    private readonly Mock<IWorkspaceActivity> activity = new();

    private readonly List<(Guid Id, ActivityEntry Entry)> added = [];

    public RequestRecordsTests() => journal.Setup(log => log.Add(It.IsAny<Guid>(), It.IsAny<ActivityEntry>())).Callback<Guid, ActivityEntry>((chat, entry) => added.Add((chat, entry)));

    private RequestRecords Records() => new(journal.Object, Mock.Of<IWorkspaceManager>(), activity.Object, Mock.Of<IWorkspaceLoops>());

    private Action? Prepare(RemoteCommand command, Func<RemoteRequest, RemoteRequest>? with = null)
    {
        RemoteRequest request = new() { Id = 1, Command = command, WorkspaceId = id };
        return Records().Prepare(with?.Invoke(request) ?? request, owner);
    }

    [Fact]
    public void Prepare_RecordsAGitActionOnceItIsInvoked()
    {
        Action? record = Prepare(RemoteCommand.GitMerge, request => request with { Name = "feature", Base = "main" });
        Assert.Empty(added);

        record!();

        (Guid chat, ActivityEntry entry) = Assert.Single(added);
        Assert.Equal(id, chat);
        Assert.Equal((ActivitySource.Git, "Merged feature into main", ActivityOutcome.Done, string.Empty), (entry.Source, entry.Title, entry.Outcome, entry.Sender));
        Assert.Equal(entry.StartedAt, entry.EndedAt);
    }

    [Fact]
    public void Prepare_LeavesThePasswordOfARemoteOut()
    {
        Prepare(RemoteCommand.GitSetRemote, request => request with { Url = "https://ada:secret@example.com/repo.git" })!();

        Assert.Equal("Set the remote to https://example.com/repo.git", added.Single().Entry.Title);
    }

    [Fact]
    public void Prepare_CutsALongCommitMessageToItsFirstLine()
    {
        Prepare(RemoteCommand.GitCommit, request => request with { Text = $"{new string('a', 300)}\nmore" })!();

        Assert.Equal($"Committed: {new string('a', 189)}...", added.Single().Entry.Title);
    }

    [Fact]
    public void Prepare_RecordsAStopOnlyWhenSomethingWasUnderWay()
    {
        activity.Setup(watch => watch.Get(id)).Returns(WorkspaceState.Ready);
        Assert.Null(Prepare(RemoteCommand.StopWorkspace));
        Assert.Null(Prepare(RemoteCommand.CancelLoop));

        activity.Setup(watch => watch.Get(id)).Returns(WorkspaceState.Managing);
        Prepare(RemoteCommand.StopWorkspace)!();

        Assert.Equal("Stopped a git action", added.Single().Entry.Title);
    }

    [Fact]
    public void Prepare_RecordsNothingThatClientsAskByThemselves()
    {
        Assert.Null(Prepare(RemoteCommand.GitSync));
        Assert.Null(Prepare(RemoteCommand.GetActivity));
        Assert.Null(Prepare(RemoteCommand.GetGitHistory));
    }
}
