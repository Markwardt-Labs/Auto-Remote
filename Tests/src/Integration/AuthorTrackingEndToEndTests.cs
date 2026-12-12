namespace Markwardt.AutoRemote.Tests.Integration;

[Collection("Git")]
public sealed class AuthorTrackingEndToEndTests : IAsyncLifetime
{
    private readonly TempFolder temp = new();

    private readonly GitService git = new();

    private readonly GitPerson owner = new("Boss", "boss@example.com");

    private readonly GitPerson ada = new("Ada", "ada@example.com");

    private readonly GitPerson ben = new("Ben", "ben@example.com");

    private SwarmTestServer server = null!;

    private IServerConnection Connection => server.Connection;

    public async Task InitializeAsync()
    {
        server = await SwarmTestServer.Start(temp.Path, "server", guestsNeedNoMachine: true);
        server.Ai = (session, prompt) =>
        {
            string text = prompt.Text.Split("\n\n[Auto Remote]\n")[0];

            if (text.StartsWith("Write a title", StringComparison.Ordinal) || text.StartsWith("This session is making a change", StringComparison.Ordinal))
            {
                return [new PromptMessageEvent { Text = "Add the feature" }];
            }

            if (text.StartsWith("Write a git commit message", StringComparison.Ordinal))
            {
                return [new PromptMessageEvent { Text = "Save the work" }];
            }

            string[] words = text.Split(' ', 3);

            if (words[0] == "write")
            {
                File.WriteAllText(Path.Combine(session.WorkspacePath!, words[1]), words[2] + "\n");
            }

            return [new PromptMessageEvent { Text = "done" }];
        };
    }

    public async Task DisposeAsync()
    {
        await server.DisposeAsync();
        temp.Dispose();
    }

    private async Task<string> Git(string folder, params string[] arguments)
    {
        GitOutput result = await git.Run(folder, ["-c", "user.name=t", "-c", "user.email=t@t", .. arguments], CancellationToken.None);
        Assert.True(result.ExitCode == 0, result.Error + result.Output);
        return result.Output.Trim();
    }

    private async Task<(WorkspaceInfo Workspace, string Folder)> Project(TrackingMode tracking)
    {
        CancellationToken none = CancellationToken.None;
        string folder = temp.Combine("project");
        Directory.CreateDirectory(folder);
        await Git(folder, "init", "--quiet", "--initial-branch=main");
        await Git(folder, "config", "user.name", "Machine");
        await Git(folder, "config", "user.email", "machine@example.com");
        await File.WriteAllTextAsync(Path.Combine(folder, "a.txt"), "one\n");
        await Git(folder, "add", "-A");
        await Git(folder, "commit", "--quiet", "-m", "first");
        WorkspaceInfo workspace = await Connection.CreateWorkspace(folder, AiService.Local, null, null, none);
        WorkspaceSettings settings = await Connection.GetWorkspaceSettings(workspace.Id, none);
        WorkspaceSettings named = await Connection.SetWorkspaceSettings(workspace.Id, settings with { CommitName = owner.Name, CommitEmail = owner.Email, Tracking = tracking }, none);
        Assert.Equal((owner.Name, owner.Email), (named.CommitName, named.CommitEmail));
        return (workspace, folder);
    }

    private async Task<IServerConnection> Guest(Guid workspaceId, GitPerson person)
    {
        CancellationToken none = CancellationToken.None;
        (string secret, IReadOnlyList<GuestKeyInfo> keys) = await Connection.CreateGuestKey(workspaceId, person.Name, person.Email, null, null, true, none);
        Assert.Contains(keys, key => key.Label == person.Name && key.Email == person.Email);
        return await new IServerConnection.Factory(new IMessageChannel.Factory(), Mock.Of<ILog>()).Connect(new ConnectionSettings { Host = "127.0.0.1", Port = server.Port, AccessKey = string.Empty, GuestKey = secret }, none);
    }

    private async Task Idle(Guid id) => await SwarmTestServer.Until(async () => await Connection.GetWorkspaceState(id, CancellationToken.None) == WorkspaceState.Ready);

    private async Task<WorkspaceInfo?> Change(Guid id) => (await Connection.ListWorkspaces(CancellationToken.None)).Sessions.FirstOrDefault(session => session.Id == id);

    private async Task<GitCommit> Newest(Guid id, string subject)
    {
        GitCommit? newest = null;
        await SwarmTestServer.Until(async () => (newest = (await Connection.GetGitHistory(id, 0, null, CancellationToken.None)).Commits[0]).Subject == subject, () => Task.FromResult(newest?.Subject ?? "no commit"));
        return newest!;
    }

    private void Credited(GitCommit commit, GitPerson author, GitPerson committer, params GitPerson[] coAuthors)
    {
        Assert.Equal(author, new GitPerson(commit.Author, commit.AuthorEmail));
        Assert.Equal(committer, commit.Committer);
        Assert.Equal(coAuthors, commit.CoAuthors);
    }

    [Fact]
    public async Task AMergedChangeCreditsItsStarterEveryoneWhoAddedToItAndWhoAskedForTheMerge()
    {
        CancellationToken none = CancellationToken.None;
        (WorkspaceInfo workspace, string folder) = await Project(TrackingMode.Simple);
        await using IServerConnection first = await Guest(workspace.Id, ada);
        await using IServerConnection second = await Guest(workspace.Id, ben);

        WorkspaceInfo change = await first.StartChange(workspace.Id, "write feature.txt hello", none);
        await SwarmTestServer.Until(async () => await Change(change.Id) is { Side.State: SideSessionState.Ready });
        await Idle(change.Id);
        await second.Prompt(change.Id, "write more.txt again", none);
        await SwarmTestServer.Until(async () => File.Exists(Path.Combine(change.Folder, "more.txt")));
        await Idle(change.Id);
        await second.SetChangeComplete(change.Id, true, none);
        await Connection.MergeChange(change.Id, none);
        await SwarmTestServer.Until(async () => await Change(change.Id) is null, async () => (await Change(change.Id))?.Side?.Error ?? "still there");

        Credited(await Newest(workspace.Id, "Add the feature"), ada, owner, ben);
        Assert.Equal("Ada <ada@example.com>|Boss <boss@example.com>", await Git(folder, "log", "-1", "--format=%an <%ae>|%cn <%ce>"));
        Assert.Equal("Co-authored-by: Ben <ben@example.com>", await Git(folder, "log", "-1", "--format=%b"));
    }

    [Fact]
    public async Task WithAutoMergeWhoMarksAChangeCompleteIsItsCommitter()
    {
        CancellationToken none = CancellationToken.None;
        (WorkspaceInfo workspace, _) = await Project(TrackingMode.Simple);
        WorkspaceSettings settings = await Connection.GetWorkspaceSettings(workspace.Id, none);
        await Connection.SetWorkspaceSettings(workspace.Id, settings with { AutoMerge = AutoMergeMode.On }, none);
        await using IServerConnection guest = await Guest(workspace.Id, ada);
        WorkspaceInfo change = await Connection.StartChange(workspace.Id, "write auto.txt yes", none);
        await SwarmTestServer.Until(async () => await Change(change.Id) is { Side.State: SideSessionState.Ready });
        await Idle(change.Id);

        await guest.SetChangeComplete(change.Id, true, none);
        await SwarmTestServer.Until(async () => await Change(change.Id) is null);

        Credited(await Newest(workspace.Id, "Add the feature"), owner, ada);
    }

    [Fact]
    public async Task InFullModeCommitsCreditThoseWhoseWorkTheyHold()
    {
        CancellationToken none = CancellationToken.None;
        (WorkspaceInfo workspace, string folder) = await Project(TrackingMode.Full);
        await using IServerConnection guest = await Guest(workspace.Id, ada);

        await guest.Prompt(workspace.Id, "write guest.txt 1", none);
        await SwarmTestServer.Until(() => Task.FromResult(File.Exists(Path.Combine(folder, "guest.txt"))));
        await Idle(workspace.Id);
        await Connection.QueueInput(workspace.Id, "write owner.txt 2", true, none);

        Credited(await Newest(workspace.Id, "Save the work"), ada, owner, owner);

        await Idle(workspace.Id);
        await File.WriteAllTextAsync(Path.Combine(folder, "hand.txt"), "3\n");
        await guest.GitCommit(workspace.Id, "By hand", none);
        Credited(await Newest(workspace.Id, "By hand"), ada, ada);

        await Idle(workspace.Id);
        await File.WriteAllTextAsync(Path.Combine(folder, "mine.txt"), "4\n");
        await Connection.GitCommit(workspace.Id, "Mine", none);
        Credited(await Newest(workspace.Id, "Mine"), owner, owner);
    }

    [Fact]
    public async Task ASquashKeepsTheFirstAuthorAndCreditsTheOthers()
    {
        CancellationToken none = CancellationToken.None;
        (WorkspaceInfo workspace, string folder) = await Project(TrackingMode.Full);
        await using IServerConnection guest = await Guest(workspace.Id, ada);
        await guest.GitCreateBranch(workspace.Id, "feature", none);
        await Idle(workspace.Id);
        await File.WriteAllTextAsync(Path.Combine(folder, "b.txt"), "2\n");
        await guest.GitCommit(workspace.Id, "By Ada", none);
        await Idle(workspace.Id);
        await File.WriteAllTextAsync(Path.Combine(folder, "c.txt"), "3\n");
        await Connection.GitCommit(workspace.Id, "By the owner", none);
        await Idle(workspace.Id);

        await Connection.GitSquash(workspace.Id, "feature", "main", "Both", none);

        Credited(await Newest(workspace.Id, "Both"), ada, owner, owner);
    }

    [Fact]
    public async Task WhatALoopCommitsIsItsStarters()
    {
        CancellationToken none = CancellationToken.None;
        (WorkspaceInfo workspace, _) = await Project(TrackingMode.Full);
        await using IServerConnection guest = await Guest(workspace.Id, ada);

        await guest.StartLoop(workspace.Id, new LoopSettings { Prompt = "write loop.txt 1", Condition = LoopCondition.Runs, Runs = 1, AutoCommit = true }, none);

        Credited(await Newest(workspace.Id, "Save the work"), ada, owner);
    }

    [Fact]
    public async Task WorkBroughtInFromASideSessionKeepsWhoItWasFor()
    {
        CancellationToken none = CancellationToken.None;
        (WorkspaceInfo workspace, string folder) = await Project(TrackingMode.Full);
        await using IServerConnection guest = await Guest(workspace.Id, ada);
        server.Ai = (session, prompt) =>
        {
            if (prompt.Text.StartsWith("Integrate the side session", StringComparison.Ordinal))
            {
                File.Copy(Path.Combine(Regex.Match(prompt.Text, "Its files are in (.+?)\\. Its change list").Groups[1].Value, "side.txt"), Path.Combine(folder, "side.txt"), true);
                PromptTool finish = session.Transient.Tools.Single(tool => tool.Name == "finish_integration");
                string id = Regex.Match(prompt.Text, "integration ([0-9a-f]{12})").Groups[1].Value;
                return [new PromptMessageEvent { Text = Task.Run(() => finish.Handler(JsonSerializer.SerializeToElement(new { integration_id = id }), CancellationToken.None)).GetAwaiter().GetResult() }];
            }

            if (prompt.Text.StartsWith("write", StringComparison.Ordinal))
            {
                File.WriteAllText(Path.Combine(session.WorkspacePath!, "side.txt"), "made\n");
            }

            return [new PromptMessageEvent { Text = "done" }];
        };

        await guest.CreateSideSession(workspace.Id, "fix", SideSessionStart.Commit, "write side.txt made", true, none);

        // Asked to be brought in when it was made, so who asked for it is who it is committed by.
        Credited(await Newest(workspace.Id, "done"), ada, ada);
    }
}
