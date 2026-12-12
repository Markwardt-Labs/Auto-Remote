namespace Markwardt.AutoRemote.Tests.Integration;

[Collection("Git")]
public sealed class SimpleModeEndToEndTests : IAsyncLifetime
{
    private readonly TempFolder temp = new();

    private readonly GitService git = new();

    private SwarmTestServer server = null!;

    private IServerConnection Connection => server.Connection;

    private readonly ManualResetEventSlim release = new(true);

    private bool resolves = true;

    private int conflicts;

    public async Task InitializeAsync()
    {
        server = await SwarmTestServer.Start(temp.Path, "server");
        server.Ai = Work;
    }

    public async Task DisposeAsync()
    {
        release.Set();
        await server.DisposeAsync();
        release.Dispose();
        temp.Dispose();
    }

    private IEnumerable<PromptEvent> Work(FakePromptSession session, FakePrompt prompt)
    {
        string text = prompt.Text.Split("\n\n[Auto Remote]\n")[0];

        if (text.StartsWith("Write a title", StringComparison.Ordinal))
        {
            return [new PromptMessageEvent { Text = "Add the first feature" }];
        }

        if (text.StartsWith("This session is making a change", StringComparison.Ordinal))
        {
            return [new PromptMessageEvent { Text = "Add the finished feature" }];
        }

        if (text.StartsWith("Write a git commit message", StringComparison.Ordinal))
        {
            return [new PromptMessageEvent { Text = "Save the work" }];
        }

        if (text.StartsWith("This produced merge conflicts in: ", StringComparison.Ordinal))
        {
            conflicts++;
            release.Wait(TimeSpan.FromSeconds(20));

            if (resolves)
            {
                File.WriteAllText(Path.Combine(session.WorkspacePath!, "shared.txt"), "both\n");
            }

            return [new PromptMessageEvent { Text = "replied" }];
        }

        string[] words = text.Split(' ', 3);

        if (words[0] == "hold")
        {
            release.Wait(TimeSpan.FromSeconds(20));
        }

        if (words[0] == "write")
        {
            File.WriteAllText(Path.Combine(session.WorkspacePath!, words[1]), words[2] + "\n");
        }

        return [new PromptMessageEvent { Text = $"did: {words[0]}" }];
    }

    private async Task<string> Git(string folder, params string[] arguments)
    {
        GitOutput result = await git.Run(folder, ["-c", "user.name=t", "-c", "user.email=t@t", .. arguments], CancellationToken.None);
        Assert.True(result.ExitCode == 0, result.Error + result.Output);
        return result.Output.Trim();
    }

    private async Task<(WorkspaceInfo Workspace, string Folder)> Project()
    {
        string folder = temp.Combine("project");
        Directory.CreateDirectory(folder);
        await Git(folder, "init", "--quiet", "--initial-branch=main");
        await File.WriteAllTextAsync(Path.Combine(folder, "a.txt"), "one\n");
        await Git(folder, "add", "-A");
        await Git(folder, "commit", "--quiet", "-m", "first");
        WorkspaceInfo workspace = await Connection.CreateWorkspace(folder, AiService.Local, null, null, CancellationToken.None);
        WorkspaceInfo simple = await Connection.SetTracking(workspace.Id, TrackingMode.Simple, CancellationToken.None);
        Assert.Equal(TrackingMode.Simple, simple.Tracking);
        return (simple, folder);
    }

    private async Task<WorkspaceInfo?> Change(Guid id) => (await Connection.ListWorkspaces(CancellationToken.None)).Sessions.FirstOrDefault(session => session.Id == id);

    private async Task Idle(Guid id) => await SwarmTestServer.Until(async () => await Connection.GetWorkspaceState(id, CancellationToken.None) == WorkspaceState.Ready);

    private async Task<WorkspaceInfo> Started(Guid main, string request)
    {
        WorkspaceInfo change = await Connection.StartChange(main, request, CancellationToken.None);
        await SwarmTestServer.Until(async () => await Change(change.Id) is { Side.State: SideSessionState.Ready });
        await Idle(change.Id);
        return (await Change(change.Id))!;
    }

    private async Task<IReadOnlyList<string>> Subjects(Guid main) => [.. (await Connection.GetGitHistory(main, 0, null, CancellationToken.None)).Commits.Select(commit => commit.Subject)];

    [Fact]
    public async Task AChangeIsStartedCompletedAndMergedIntoMain()
    {
        (WorkspaceInfo workspace, string folder) = await Project();

        WorkspaceInfo change = await Started(workspace.Id, "write feature.txt hello");

        Assert.Empty(await Connection.GetGitChanges(workspace.Id, CancellationToken.None));
        Assert.Empty(await Connection.GetGitChanges(change.Id, CancellationToken.None));
        Assert.True((await Connection.GetGitStatus(change.Id, CancellationToken.None)).IsRepo);
        Assert.Equal("Add the finished feature", (await Change(change.Id))!.Side!.Title);
        Assert.True(File.Exists(Path.Combine(change.Folder, "feature.txt")));
        Assert.False(File.Exists(Path.Combine(folder, "feature.txt")));
        Assert.Empty(await Git(folder, "status", "--porcelain"));
        Assert.Equal("main", await Git(folder, "symbolic-ref", "--short", "HEAD"));
        Assert.False((await Change(change.Id))!.Side!.IsComplete);

        WorkspaceInfo complete = await Connection.SetChangeComplete(change.Id, true, CancellationToken.None);
        Assert.True(complete.Side!.IsComplete);

        await Connection.Prompt(change.Id, "write more.txt again", CancellationToken.None);
        await SwarmTestServer.Until(async () => await Change(change.Id) is { Side.IsComplete: false });
        await Idle(change.Id);
        await Connection.SetChangeComplete(change.Id, true, CancellationToken.None);

        await Connection.MergeChange(change.Id, CancellationToken.None);
        await SwarmTestServer.Until(async () => await Change(change.Id) is null, async () => (await Change(change.Id))?.Side?.Error ?? "still there");

        Assert.Equal("hello\n", await File.ReadAllTextAsync(Path.Combine(folder, "feature.txt")));
        Assert.Equal("again\n", await File.ReadAllTextAsync(Path.Combine(folder, "more.txt")));
        Assert.Equal("main", await Git(folder, "symbolic-ref", "--short", "HEAD"));
        Assert.Empty(await Git(folder, "status", "--porcelain"));
        Assert.Equal("Add the finished feature", (await Subjects(workspace.Id))[0]);
        Assert.Equal(2, (await Subjects(workspace.Id)).Count);
        Assert.Single((await Git(folder, "branch", "--format=%(refname:short)")).Split('\n'));
        Assert.Single((await Git(folder, "worktree", "list")).Split('\n'));
    }

    [Fact]
    public async Task AutoMergeMergesAChangeWhenItIsMarkedComplete()
    {
        (WorkspaceInfo workspace, string folder) = await Project();
        WorkspaceSettings settings = await Connection.GetWorkspaceSettings(workspace.Id, CancellationToken.None);
        await Connection.SetWorkspaceSettings(workspace.Id, settings with { AutoMerge = AutoMergeMode.Owner }, CancellationToken.None);
        WorkspaceInfo change = await Started(workspace.Id, "write auto.txt yes");

        await Connection.SetChangeComplete(change.Id, true, CancellationToken.None);
        await SwarmTestServer.Until(async () => await Change(change.Id) is null);

        Assert.True(File.Exists(Path.Combine(folder, "auto.txt")));
    }

    [Fact]
    public async Task ChangesAreMergedOneAfterAnotherEvenWhenTheyTouchTheSameFile()
    {
        (WorkspaceInfo workspace, string folder) = await Project();
        WorkspaceInfo first = await Started(workspace.Id, "write first.txt 1");
        WorkspaceInfo second = await Started(workspace.Id, "write second.txt 2");
        await Connection.SetChangeComplete(first.Id, true, CancellationToken.None);
        await Connection.SetChangeComplete(second.Id, true, CancellationToken.None);

        await Connection.MergeChange(first.Id, CancellationToken.None);
        await Connection.MergeChange(second.Id, CancellationToken.None);
        await SwarmTestServer.Until(async () => await Change(first.Id) is null && await Change(second.Id) is null);

        Assert.True(File.Exists(Path.Combine(folder, "first.txt")));
        Assert.True(File.Exists(Path.Combine(folder, "second.txt")));
        Assert.Equal(3, (await Subjects(workspace.Id)).Count);
        Assert.Empty(await Git(folder, "status", "--porcelain"));
    }

    [Fact]
    public async Task MainRefusesWorkTheWayItDoesInSimpleAndMergeNeedsACleanMain()
    {
        (WorkspaceInfo workspace, string folder) = await Project();

        await Assert.ThrowsAsync<RemoteException>(() => Connection.Prompt(workspace.Id, "write x.txt no", CancellationToken.None));
        await Assert.ThrowsAsync<RemoteException>(() => Connection.CreateSideSession(workspace.Id, "side", SideSessionStart.Commit, null, false, CancellationToken.None));

        WorkspaceInfo change = await Started(workspace.Id, "write feature.txt hello");
        await Connection.SetChangeComplete(change.Id, true, CancellationToken.None);
        await File.WriteAllTextAsync(Path.Combine(folder, "dirty.txt"), "dirty\n");

        await Assert.ThrowsAsync<RemoteException>(() => Connection.MergeChange(change.Id, CancellationToken.None));
        await Assert.ThrowsAsync<RemoteException>(() => Connection.SetTracking(workspace.Id, TrackingMode.Full, CancellationToken.None));

        await Connection.GitReset(workspace.Id, CancellationToken.None);
        File.Delete(Path.Combine(folder, "dirty.txt"));
        await Git(folder, "clean", "-fdq");
        await Connection.MergeChange(change.Id, CancellationToken.None);
        await SwarmTestServer.Until(async () => await Change(change.Id) is null);
        Assert.True(File.Exists(Path.Combine(folder, "feature.txt")));
    }

    private async Task<(WorkspaceInfo First, WorkspaceInfo Second)> Conflicting(Guid main)
    {
        WorkspaceInfo first = await Started(main, "write shared.txt one");
        WorkspaceInfo second = await Started(main, "write shared.txt two");
        await Connection.SetChangeComplete(first.Id, true, CancellationToken.None);
        await Connection.SetChangeComplete(second.Id, true, CancellationToken.None);
        await Connection.MergeChange(first.Id, CancellationToken.None);
        await SwarmTestServer.Until(async () => await Change(first.Id) is null);
        return (first, second);
    }

    private async Task Refused(Func<Task> call, string reason) => Assert.Contains(reason, (await Assert.ThrowsAsync<RemoteException>(call)).Message);

    private async Task NothingIsLeft(string folder)
    {
        Assert.Equal("main", await Git(folder, "branch", "--format=%(refname:short)"));
        Assert.Single((await Git(folder, "worktree", "list")).Split('\n'));
        Assert.Empty(await Git(folder, "status", "--porcelain"));
    }

    [Fact]
    public async Task TheAiOfTheWorkspaceResolvesAConflictBetweenTwoChanges()
    {
        (WorkspaceInfo workspace, string folder) = await Project();
        (_, WorkspaceInfo second) = await Conflicting(workspace.Id);

        await Connection.MergeChange(second.Id, CancellationToken.None);
        await SwarmTestServer.Until(async () => await Change(second.Id) is null, async () => (await Change(second.Id))?.Side?.Error ?? "still there");

        Assert.Equal(1, conflicts);
        Assert.Equal("both\n", await File.ReadAllTextAsync(Path.Combine(folder, "shared.txt")));
        Assert.Equal(3, (await Subjects(workspace.Id)).Count);
        await NothingIsLeft(folder);
    }

    [Fact]
    public async Task AConflictTheAiCannotResolveKeepsTheChangeWhichCanBeMergedAgain()
    {
        (WorkspaceInfo workspace, string folder) = await Project();
        (_, WorkspaceInfo second) = await Conflicting(workspace.Id);
        string head = await Git(folder, "rev-parse", "HEAD");
        resolves = false;

        await Connection.MergeChange(second.Id, CancellationToken.None);
        await SwarmTestServer.Until(async () => await Change(second.Id) is { Side: { IsMerging: false, Error: not null } });

        Assert.True((await Change(second.Id))!.Side!.IsComplete);
        Assert.Equal(head, await Git(folder, "rev-parse", "HEAD"));
        Assert.Equal("one\n", await File.ReadAllTextAsync(Path.Combine(folder, "shared.txt")));
        Assert.Empty(await Git(folder, "status", "--porcelain"));
        Assert.Equal("two\n", await File.ReadAllTextAsync(Path.Combine(second.Folder, "shared.txt")));
        await Idle(workspace.Id);
        resolves = true;

        await Connection.MergeChange(second.Id, CancellationToken.None);
        await SwarmTestServer.Until(async () => await Change(second.Id) is null, async () => (await Change(second.Id))?.Side?.Error ?? "still there");

        Assert.Equal("both\n", await File.ReadAllTextAsync(Path.Combine(folder, "shared.txt")));
        await NothingIsLeft(folder);
    }

    [Fact]
    public async Task TheWorkspaceCannotBeResetAndAChangeCannotBeAlteredWhileItIsMerged()
    {
        (WorkspaceInfo workspace, string folder) = await Project();
        (_, WorkspaceInfo second) = await Conflicting(workspace.Id);
        release.Reset();

        await Connection.MergeChange(second.Id, CancellationToken.None);
        await SwarmTestServer.Until(() => Task.FromResult(conflicts == 1));

        await Refused(() => Connection.GitReset(workspace.Id, CancellationToken.None), "being merged");
        await Refused(() => Connection.SetChangeComplete(second.Id, false, CancellationToken.None), "being merged");

        release.Set();
        await SwarmTestServer.Until(async () => await Change(second.Id) is null);
        await NothingIsLeft(folder);
    }

    [Fact]
    public async Task AMergeTheServerWasStoppedInGoesOnAfterItStarts()
    {
        (WorkspaceInfo workspace, string folder) = await Project();
        (_, WorkspaceInfo second) = await Conflicting(workspace.Id);
        release.Reset();
        await Connection.MergeChange(second.Id, CancellationToken.None);
        await SwarmTestServer.Until(() => Task.FromResult(conflicts == 1));

        Task restarted = server.Restart("server");
        await Task.Delay(500);
        release.Set();
        await restarted;

        await SwarmTestServer.Until(async () => await Change(second.Id) is null, async () => (await Change(second.Id))?.Side?.Error ?? "still there");

        Assert.Equal("both\n", await File.ReadAllTextAsync(Path.Combine(folder, "shared.txt")));
        await NothingIsLeft(folder);
    }

    [Fact]
    public async Task LoopsDelegatedTasksAndSideSessionIntegrationAreRefused()
    {
        (WorkspaceInfo workspace, _) = await Project();

        await Refused(() => Connection.StartLoop(workspace.Id, new LoopSettings { Prompt = "again" }, CancellationToken.None), "Start a change");
        await Refused(() => Connection.DelegateTask(workspace.Id, new SwarmTaskRequest { Title = "t", Instructions = "do it" }, CancellationToken.None), "Start a change");
        WorkspaceInfo change = await Started(workspace.Id, "write c.txt c");
        await Refused(() => Connection.IntegrateSideSession(change.Id, CancellationToken.None), "Changes take the place");
    }

    [Fact]
    public async Task SimpleIsRefusedWhileTheWorkspaceWorks()
    {
        (WorkspaceInfo workspace, _) = await Project();
        await Connection.SetTracking(workspace.Id, TrackingMode.Full, CancellationToken.None);
        release.Reset();
        await Connection.Prompt(workspace.Id, "hold on", CancellationToken.None);
        await SwarmTestServer.Until(async () => await Connection.GetWorkspaceState(workspace.Id, CancellationToken.None) == WorkspaceState.Working);
        WorkspaceSettings settings = await Connection.GetWorkspaceSettings(workspace.Id, CancellationToken.None);

        await Assert.ThrowsAsync<RemoteException>(() => Connection.SetTracking(workspace.Id, TrackingMode.Simple, CancellationToken.None));
        await Assert.ThrowsAsync<RemoteException>(() => Connection.SetWorkspaceSettings(workspace.Id, settings with { Tracking = TrackingMode.Simple }, CancellationToken.None));

        release.Set();
        await Idle(workspace.Id);
        Assert.Equal(TrackingMode.Simple, (await Connection.SetTracking(workspace.Id, TrackingMode.Simple, CancellationToken.None)).Tracking);
    }

    [Fact]
    public async Task NoneHasNoRepositoryForTheClientAndRefusesGit()
    {
        (WorkspaceInfo workspace, string folder) = await Project();
        await Connection.SetTracking(workspace.Id, TrackingMode.None, CancellationToken.None);

        Assert.False((await Connection.GetGitStatus(workspace.Id, CancellationToken.None)).IsRepo);
        await Assert.ThrowsAsync<RemoteException>(() => Connection.GitReset(workspace.Id, CancellationToken.None));
        await Assert.ThrowsAsync<RemoteException>(() => Connection.StartChange(workspace.Id, "write a.txt no", CancellationToken.None));
        await Connection.Prompt(workspace.Id, "write free.txt yes", CancellationToken.None);
        await SwarmTestServer.Until(() => Task.FromResult(File.Exists(Path.Combine(folder, "free.txt"))));
        Assert.True(Directory.Exists(Path.Combine(folder, ".git")));
    }

    [Fact]
    public async Task DeletingAPendingChangeLeavesNothingOfIt()
    {
        (WorkspaceInfo workspace, string folder) = await Project();
        WorkspaceInfo change = await Started(workspace.Id, "write gone.txt soon");

        await Connection.DeleteSideSession(change.Id, CancellationToken.None);
        await SwarmTestServer.Until(async () => await Change(change.Id) is null);

        Assert.False(File.Exists(Path.Combine(folder, "gone.txt")));
        await NothingIsLeft(folder);
    }
}
