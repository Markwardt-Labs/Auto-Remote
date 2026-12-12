namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class GitViewModelTests
{
    private readonly Mock<IServerConnection> connection = new();

    private readonly Guid id = Guid.NewGuid();

    private GitStatus status = new() { IsRepo = true, Branch = "main", Commit = "abc1234", Message = "first", HasChanges = true, Remote = "https://x/app.git" };

    private List<GitChange> changes = [new() { Path = "src/a.txt", Status = GitChangeStatus.Modified }, new() { Path = "src/new/b.txt", Status = GitChangeStatus.Added }, new() { Path = "bin/", Status = GitChangeStatus.Ignored }];

    public GitViewModelTests()
    {
        connection.Setup(x => x.GetGitStatus(id, It.IsAny<CancellationToken>())).ReturnsAsync(() => status);
        connection.Setup(x => x.GetGitChanges(id, It.IsAny<CancellationToken>())).ReturnsAsync(() => changes);
    }

    private async Task Until(Func<bool> condition)
    {
        for (int attempt = 0; attempt < 250 && !condition(); attempt++)
        {
            await Task.Delay(20);
        }

        Assert.True(condition());
    }

    private RemoteEvent Event(RemoteEventKind kind, bool? working = null, Guid? workspace = null) => new() { Kind = kind, WorkspaceId = workspace ?? id, Working = working, Path = string.Empty };

    [Fact]
    public async Task Start_ReadsTheStatusAndBuildsTheChangeTreeWithoutIgnoredPaths()
    {
        GitViewModel git = new(connection.Object, id);

        await git.Start();

        Assert.True(git.IsRepo);
        Assert.Equal("main", git.Title);
        Assert.Equal("first", git.Message);
        Assert.Equal("abc1234", git.Commit);
        Assert.True(git.HasChanges);
        Assert.Equal("https://x/app.git", git.Remote);
        ChangeNode src = Assert.Single(git.ChangeTree);
        Assert.Equal("src", src.Name);
        Assert.Equal(["new", "a.txt"], src.Children.Select(child => child.Name));
        Assert.Equal(GitChangeStatus.Added, src.Children[0].Children[0].Status);
        Assert.Equal("src/new/b.txt", src.Children[0].Children[0].Path);
    }

    [Fact]
    public async Task Start_ForAFolderThatIsNotARepositoryShowsNothingAndRefusesChangesMode()
    {
        status = new GitStatus { IsRepo = false };
        GitViewModel git = new(connection.Object, id);

        await git.Start();
        git.IsChangesMode = true;

        Assert.False(git.IsRepo);
        Assert.False(git.IsChangesMode);
        connection.Verify(x => x.GetGitChanges(id, It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Title_FallsBackToTheTagOrANoteWithoutABranch()
    {
        GitViewModel git = new(connection.Object, id);
        status = status with { Branch = null, Tag = "v1" };
        await git.Refresh();
        Assert.Equal("v1", git.Title);
        Assert.False(git.HasTag);

        status = status with { Branch = null, Tag = null };
        await git.Refresh();
        Assert.Equal("Detached head", git.Title);

        status = new GitStatus { IsRepo = true, Branch = "main", Tag = "v2" };
        await git.Refresh();
        Assert.Equal("v2", git.Tag);
        Assert.True(git.HasTag);
        Assert.Equal(string.Empty, git.Commit);
    }

    [Fact]
    public async Task StatusOf_ColorsFilesFoldersAndIgnoredPaths()
    {
        GitViewModel git = new(connection.Object, id);
        await git.Start();

        Assert.Equal(GitChangeStatus.Modified, git.StatusOf("src/a.txt", false));
        Assert.Equal(GitChangeStatus.Added, git.StatusOf("src/new/b.txt", false));
        Assert.Equal(GitChangeStatus.Modified, git.StatusOf("src", true));
        Assert.Equal(GitChangeStatus.Added, git.StatusOf("src/new", true));
        Assert.Equal(GitChangeStatus.Ignored, git.StatusOf("bin", true));
        Assert.Equal(GitChangeStatus.Ignored, git.StatusOf("bin/out.dll", false));
        Assert.Equal(GitChangeStatus.Ignored, git.StatusOf(".git", true));
        Assert.Equal(GitChangeStatus.Ignored, git.StatusOf(".git/HEAD", false));
        Assert.Null(git.StatusOf("docs", true));
        Assert.Null(git.StatusOf("README.md", false));
    }

    [Fact]
    public async Task Refresh_WhileOneRunsRunsOnceMoreInsteadOfOverlapping()
    {
        TaskCompletionSource<GitStatus> gate = new();
        int calls = 0;
        connection.Setup(x => x.GetGitStatus(id, It.IsAny<CancellationToken>())).Returns(() => ++calls == 1 ? gate.Task : Task.FromResult(status));
        GitViewModel git = new(connection.Object, id);

        Task first = git.Refresh();
        await git.Refresh();
        await git.Refresh();
        gate.SetResult(status);
        await first;

        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task ChangedFiles_OpeningOneRequestsItsDiffAndFoldersToggle()
    {
        GitViewModel git = new(connection.Object, id);
        await git.Start();
        List<(string, string?)> requested = [];
        git.DiffRequested += (path, commit) => requested.Add((path, commit));

        ChangeNode src = git.ChangeTree[0];
        src.OpenCommand.Execute(null);
        Assert.False(src.IsExpanded);
        src.OpenCommand.Execute(null);
        Assert.True(src.IsExpanded);
        src.Children[1].OpenCommand.Execute(null);

        Assert.Equal([("src/a.txt", (string?)null)], requested);
        git.ToggleChangesModeCommand.Execute(null);
        Assert.True(git.IsChangesMode);
        git.ToggleChangesModeCommand.Execute(null);
        Assert.False(git.IsChangesMode);
    }

    [Fact]
    public async Task Confirm_ClosesThePopupAtOnceAndReopensItWithTheErrorIfTheActionFails()
    {
        status = status with { HasIdentity = true };
        TaskCompletionSource<bool> finished = new();
        connection.Setup(x => x.GitCommit(id, "my message", It.IsAny<CancellationToken>())).Returns(async () =>
        {
            await finished.Task;
            throw new RemoteException("nothing to commit");
        });
        GitViewModel git = new(connection.Object, id);
        await git.Start();
        git.CommitCommand.Execute(null);
        await Until(() => git.IsPrompting);
        git.PromptText = "my message";
        Assert.True(git.IsPrompting);

        git.ConfirmCommand.Execute(null);

        Assert.False(git.IsPrompting);
        finished.SetResult(true);
        await Until(() => git.IsPrompting);
        Assert.Equal("my message", git.PromptText);
        Assert.Equal("nothing to commit", git.Error);
    }

    [Fact]
    public async Task Confirm_LeavesThePopupClosedWhenTheActionSucceeds()
    {
        status = status with { HasIdentity = true };
        GitViewModel git = new(connection.Object, id);
        await git.Start();
        git.CommitCommand.Execute(null);
        await Until(() => git.IsPrompting);
        git.PromptText = "done";

        git.ConfirmCommand.Execute(null);
        await Until(() => connection.Invocations.Any(call => call.Method.Name == nameof(IServerConnection.GitCommit)));

        Assert.False(git.IsPrompting);
        connection.Verify(x => x.GitCommit(id, "done", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task AutoCommit_CommitsWithTheMessageTheAiWrote()
    {
        status = status with { HasIdentity = true };
        connection.Setup(x => x.GenerateCommitMessage(id, It.IsAny<CancellationToken>())).ReturnsAsync("Fix the login timeout");
        GitViewModel git = new(connection.Object, id);
        await git.Start();

        git.AutoCommitCommand.Execute(null);
        await Until(() => connection.Invocations.Any(call => call.Method.Name == nameof(IServerConnection.GitAutoCommit)));

        Assert.False(git.IsPrompting);
        connection.Verify(x => x.GitAutoCommit(id, "Fix the login timeout", It.IsAny<CancellationToken>()), Times.Once);
        // A plain commit would leave the chat without its note.
        connection.Verify(x => x.GitCommit(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task AutoCommit_DoesNotCommitAndTellsTheUserWhyWhenTheAiCannotWriteAMessage()
    {
        status = status with { HasIdentity = true };
        connection.Setup(x => x.GenerateCommitMessage(id, It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("There is nothing to commit."));
        GitViewModel git = new(connection.Object, id);
        await git.Start();

        git.AutoCommitCommand.Execute(null);
        await Until(() => git.Prompt == GitPrompt.Notice);

        Assert.Equal(("Auto Commit", "There is nothing to commit."), (git.PromptTitle, git.PromptHint));
        connection.Verify(x => x.GitAutoCommit(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task AutoCommit_TellsTheUserWhyWhenTheCommitItselfIsRefusedAndShowsTheNoticeEvenWhileTheAiWorks()
    {
        status = status with { HasIdentity = true };
        connection.Setup(x => x.GenerateCommitMessage(id, It.IsAny<CancellationToken>())).ReturnsAsync("Fix it");
        connection.Setup(x => x.GitAutoCommit(id, "Fix it", It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("The AI is working."));
        GitViewModel git = new(connection.Object, id);
        await git.Start();

        git.AutoCommitCommand.Execute(null);
        await Until(() => git.Prompt == GitPrompt.Notice);

        Assert.Equal(("Auto Commit", "The AI is working."), (git.PromptTitle, git.PromptHint));
    }

    [Fact]
    public async Task AutoCommit_AsksForTheGitIdentityFirstAndThenGoesOn()
    {
        status = status with { HasIdentity = false };
        connection.Setup(x => x.GenerateCommitMessage(id, It.IsAny<CancellationToken>())).ReturnsAsync("Add tests");
        GitViewModel git = new(connection.Object, id);
        await git.Start();

        git.AutoCommitCommand.Execute(null);
        await Until(() => git.IsPrompting);

        Assert.Equal(GitPrompt.Identity, git.Prompt);
        connection.Verify(x => x.GenerateCommitMessage(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        git.PromptText = "Ann";
        git.PromptEmail = "ann@example.com";

        git.ConfirmCommand.Execute(null);
        await Until(() => connection.Invocations.Any(call => call.Method.Name == nameof(IServerConnection.GitAutoCommit)));

        connection.Verify(x => x.GitSetIdentity(id, "Ann", "ann@example.com", It.IsAny<CancellationToken>()), Times.Once);
        connection.Verify(x => x.GitAutoCommit(id, "Add tests", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void Commit_NamesItsAuthorCoAuthorsAndCommitter()
    {
        GitViewModel git = new(connection.Object, id);
        GitCommit commit = new() { Hash = "abc1234def", Subject = "Fix", Author = "Ada", AuthorEmail = "ada@example.com", Date = DateTimeOffset.UnixEpoch, Parents = [], Refs = [], Committer = new("Boss", "boss@example.com"), CoAuthors = [new("Ben", "ben@example.com"), new("Cy", string.Empty)] };

        GitCommitViewModel shown = new(connection.Object, id, commit, _ => { }, git);
        GitCommitViewModel bare = new(connection.Object, id, commit with { Committer = null, CoAuthors = [] }, _ => { }, git);

        Assert.Equal("Ada <ada@example.com>", shown.AuthorLine);
        Assert.Equal("Ben <ben@example.com>\nCy", shown.CoAuthorLines);
        Assert.Equal("Boss <boss@example.com>", shown.CommitterLine);
        Assert.False(bare.HasCoAuthors);
        Assert.False(bare.HasCommitter);
    }
}
