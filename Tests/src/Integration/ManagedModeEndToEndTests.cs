namespace Markwardt.AutoRemote.Tests.Integration;

[Collection("Git")]
public sealed class ManagedModeEndToEndTests : IAsyncLifetime
{
    private readonly TempFolder temp = new();

    private readonly GitService git = new();

    private TestServer server = null!;

    private IServerConnection Connection => server.Connection;

    private readonly ManualResetEventSlim release = new(true);

    private bool resolves = true;

    private int conflicts;

    public async Task InitializeAsync()
    {
        server = await TestServer.Start(temp.Path, "server");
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
        WorkspaceInfo managed = await Connection.SetTracking(workspace.Id, TrackingMode.Managed, CancellationToken.None);
        Assert.Equal(TrackingMode.Managed, managed.Tracking);
        return (managed, folder);
    }

    private async Task<WorkspaceInfo?> Change(Guid id) => (await Connection.ListWorkspaces(CancellationToken.None)).Sessions.FirstOrDefault(session => session.Id == id);

    private async Task Idle(Guid id) => await TestServer.Until(async () => await Connection.GetWorkspaceState(id, CancellationToken.None) == WorkspaceState.Ready);

    private async Task<WorkspaceInfo> Started(Guid main, string request)
    {
        WorkspaceInfo change = await Connection.StartChange(main, request, CancellationToken.None);
        await TestServer.Until(async () => await Change(change.Id) is { Side.State: SideSessionState.Ready });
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

        await Assert.ThrowsAsync<RemoteException>(() => Connection.Prompt(change.Id, "write more.txt again", CancellationToken.None));
        await Assert.ThrowsAsync<RemoteException>(() => Connection.QueueInput(change.Id, new InputOptions { Text = "write more.txt again" }, null, CancellationToken.None));
        Assert.False(File.Exists(Path.Combine(change.Folder, "more.txt")));
        await Connection.SetChangeComplete(change.Id, false, CancellationToken.None);
        await Connection.Prompt(change.Id, "write more.txt again", CancellationToken.None);
        await Idle(change.Id);
        await Connection.SetChangeComplete(change.Id, true, CancellationToken.None);

        await Connection.MergeChange(change.Id, CancellationToken.None);
        await TestServer.Until(async () => await Change(change.Id) is null, async () => (await Change(change.Id))?.Side?.Error ?? "still there");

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
    public async Task AChangeStartedAsALoopIsCompletedOnlyByEndingTheLoop()
    {
        (WorkspaceInfo workspace, _) = await Project();
        LoopSettings repeated = new() { Prompt = string.Empty, Condition = LoopCondition.Runs, Runs = 3, IntervalSeconds = 3600 };

        WorkspaceInfo change = await Connection.StartChange(workspace.Id, "write looped.txt again", CancellationToken.None, repeated);
        await TestServer.Until(async () => await Connection.GetLoop(change.Id, CancellationToken.None) is { Runs: 1, IsRunning: false });
        await Idle(change.Id);

        Assert.True(File.Exists(Path.Combine(change.Folder, "looped.txt")));
        await Assert.ThrowsAsync<RemoteException>(() => Connection.SetChangeComplete(change.Id, true, CancellationToken.None));
        await Assert.ThrowsAsync<RemoteException>(() => Connection.MergeChange(change.Id, CancellationToken.None));
        Assert.NotNull(await Connection.GetLoop(change.Id, CancellationToken.None));

        await TestServer.Until(async () =>
        {
            // The commit of the run may still be under way.
            try
            {
                return (await Connection.SetChangeComplete(change.Id, true, CancellationToken.None, true)).Side!.IsComplete;
            }
            catch (RemoteException)
            {
                return false;
            }
        });

        Assert.Null(await Connection.GetLoop(change.Id, CancellationToken.None));
        await Assert.ThrowsAsync<RemoteException>(() => Connection.StartLoop(change.Id, repeated with { Prompt = "write more.txt again" }, CancellationToken.None));
    }

    [Fact]
    public async Task AChangeMarkedToCompleteByItselfIsCompletedByItsNextWorkWhenItDoesNone()
    {
        (WorkspaceInfo workspace, _) = await Project();
        WorkspaceInfo change = await Started(workspace.Id, "write first.txt yes");

        Assert.True((await Connection.SetChangeAutoComplete(change.Id, true, CancellationToken.None)).Side!.AutoComplete);
        await Task.Delay(TimeSpan.FromSeconds(2));
        Assert.False((await Change(change.Id))!.Side!.IsComplete);

        await Connection.Prompt(change.Id, "write second.txt yes", CancellationToken.None);
        await TestServer.Until(async () => (await Change(change.Id))!.Side!.IsComplete);
        Assert.True(File.Exists(Path.Combine(change.Folder, "second.txt")));

        // Marked incomplete, it waits for more work rather than being marked again.
        await Connection.SetChangeComplete(change.Id, false, CancellationToken.None);
        await Task.Delay(TimeSpan.FromSeconds(2));
        Assert.False((await Change(change.Id))!.Side!.IsComplete);
    }

    [Fact]
    public async Task AChangeMarkedToCompleteAndMergeByItselfWhileItWorksIsMergedOnceThatIsDone()
    {
        (WorkspaceInfo workspace, string folder) = await Project();
        release.Reset();
        WorkspaceInfo change = await Connection.StartChange(workspace.Id, "hold on", CancellationToken.None);
        await TestServer.Until(async () => await Connection.GetWorkspaceState(change.Id, CancellationToken.None) == WorkspaceState.Working);

        await Connection.SetChangeAutoComplete(change.Id, true, CancellationToken.None);
        await Connection.SetChangeAutoMerge(change.Id, true, CancellationToken.None);
        await File.WriteAllTextAsync(Path.Combine(change.Folder, "held.txt"), "kept\n");
        release.Set();

        await TestServer.Until(async () => await Change(change.Id) is null, async () => (await Change(change.Id))?.Side?.Error ?? "still there");
        Assert.True(File.Exists(Path.Combine(folder, "held.txt")));
    }

    [Fact]
    public async Task WorkThatIsStoppedDoesNotCompleteAChange()
    {
        (WorkspaceInfo workspace, _) = await Project();
        release.Reset();
        WorkspaceInfo change = await Connection.StartChange(workspace.Id, "hold on", CancellationToken.None, autoComplete: true);
        await TestServer.Until(async () => await Connection.GetWorkspaceState(change.Id, CancellationToken.None) == WorkspaceState.Working);

        await Connection.StopWorkspace(change.Id, CancellationToken.None);
        release.Set();
        await Idle(change.Id);
        await Task.Delay(TimeSpan.FromSeconds(2));

        Assert.Equal((true, false), ((await Change(change.Id))!.Side!.AutoComplete, (await Change(change.Id))!.Side!.IsComplete));
    }

    private async Task<IReadOnlyList<ChangeCycle>> Cycles(Guid main) => (await Connection.ListWorkspaces(CancellationToken.None)).Workspaces.Single(workspace => workspace.Id == main).Cycles ?? [];

    private async Task<IReadOnlyList<WorkspaceInfo>> Made(Guid main) => [.. (await Connection.ListWorkspaces(CancellationToken.None)).Sessions.Where(session => session.Side!.ParentId == main)];

    private CycleSettings Cycle(string prompt, int interval = 3600) => new() { Repeat = new LoopSettings { Prompt = prompt, IntervalSeconds = interval }, MaxWorking = 1 };

    [Fact]
    public async Task ACycleStartsChangesUntilAsManyAreCompleteAsMayBe()
    {
        (WorkspaceInfo workspace, _) = await Project();

        await Connection.SaveCycle(workspace.Id, null, Cycle("write cycled.txt yes", 0) with { MaxCompleted = 2 }, CancellationToken.None);

        await TestServer.Until(async () => (await Made(workspace.Id)).Count(change => change.Side!.IsComplete) == 2, async () => string.Join(", ", (await Made(workspace.Id)).Select(change => $"{change.Side!.Title} {change.Side.IsComplete} {change.Side.Error}")));
        await Task.Delay(TimeSpan.FromSeconds(2));
        IReadOnlyList<WorkspaceInfo> made = await Made(workspace.Id);
        ChangeCycle cycle = Assert.Single(await Cycles(workspace.Id));
        Assert.Equal((2, 2, (string?)null), (made.Count, cycle.Created, cycle.Error));
        Assert.All(made, change => Assert.Equal((cycle.Id, true, false), (change.Side!.CycleId!.Value, change.Side.AutoComplete, change.Side.AutoMerge)));
        await Assert.ThrowsAsync<RemoteException>(() => Connection.SetTracking(workspace.Id, TrackingMode.Full, CancellationToken.None));

        Assert.Empty((await Connection.DeleteCycle(workspace.Id, cycle.Id, CancellationToken.None)).Cycles ?? []);
        Assert.Equal(2, (await Made(workspace.Id)).Count);
    }

    [Fact]
    public async Task ACycleKeepsAMinOfChangesCompleteWithoutWaitingForItsInterval()
    {
        (WorkspaceInfo workspace, _) = await Project();

        await Connection.SaveCycle(workspace.Id, null, Cycle("write cycled.txt yes") with { MinCompleted = 2 }, CancellationToken.None);

        await TestServer.Until(async () => (await Made(workspace.Id)).Count(change => change.Side!.IsComplete) == 2);
        await Task.Delay(TimeSpan.FromSeconds(2));
        Assert.Equal(2, (await Made(workspace.Id)).Count);
    }

    [Fact]
    public async Task ACycleThatMergesEndsOnceItStartedAsManyChangesAsItIsSetTo()
    {
        (WorkspaceInfo workspace, string folder) = await Project();
        CycleSettings settings = Cycle("write merged.txt yes", 0) with { AutoMerge = true };

        await Connection.SaveCycle(workspace.Id, null, settings with { Repeat = settings.Repeat with { Condition = LoopCondition.Runs, Runs = 1 } }, CancellationToken.None);

        await TestServer.Until(async () => (await Made(workspace.Id)).Count == 0 && (await Cycles(workspace.Id)).Count == 0 && File.Exists(Path.Combine(folder, "merged.txt")));
    }

    [Fact]
    public async Task APausedCycleStartsNothingUntilItIsResumed()
    {
        (WorkspaceInfo workspace, _) = await Project();
        release.Reset();
        ChangeCycle cycle = Assert.Single((await Connection.SaveCycle(workspace.Id, null, Cycle("hold on", 0) with { AutoComplete = false }, CancellationToken.None)).Cycles!);
        await TestServer.Until(async () => (await Made(workspace.Id)).Count == 1);

        Assert.True(Assert.Single((await Connection.SetCycleEnabled(workspace.Id, cycle.Id, false, CancellationToken.None)).Cycles!).IsPaused);
        await Connection.SaveCycle(workspace.Id, cycle.Id, Cycle("hold on", 0) with { MaxWorking = 2, AutoComplete = false }, CancellationToken.None);
        await Task.Delay(TimeSpan.FromSeconds(2));
        Assert.Single(await Made(workspace.Id));

        await Connection.SetCycleEnabled(workspace.Id, cycle.Id, true, CancellationToken.None);
        await TestServer.Until(async () => (await Made(workspace.Id)).Count == 2);
        await Task.Delay(TimeSpan.FromSeconds(2));
        Assert.Equal(2, (await Made(workspace.Id)).Count);
        await Connection.DeleteCycle(workspace.Id, cycle.Id, CancellationToken.None);
        release.Set();
    }

    [Theory]
    [InlineData("interval")]
    [InlineData("order")]
    [InlineData("merge")]
    [InlineData("prompt")]
    public async Task ACycleThatCannotBeIsRefused(string wrong)
    {
        (WorkspaceInfo workspace, _) = await Project();
        CycleSettings settings = wrong switch
        {
            "interval" => Cycle("write x.txt yes", 0) with { MaxWorking = null },
            "order" => Cycle("write x.txt yes") with { MinWorking = 2 },
            "merge" => Cycle("write x.txt yes") with { AutoMerge = true, MinCompleted = 1 },
            _ => Cycle("  ")
        };

        await Assert.ThrowsAsync<RemoteException>(() => Connection.SaveCycle(workspace.Id, null, settings, CancellationToken.None));
        Assert.Empty(await Cycles(workspace.Id));
    }

    [Fact]
    public async Task AutoMergeMergesAChangeWhenItIsMarkedComplete()
    {
        (WorkspaceInfo workspace, string folder) = await Project();
        WorkspaceSettings settings = await Connection.GetWorkspaceSettings(workspace.Id, CancellationToken.None);
        await Connection.SetWorkspaceSettings(workspace.Id, settings with { AutoMerge = AutoMergeMode.Owner }, CancellationToken.None);
        WorkspaceInfo change = await Started(workspace.Id, "write auto.txt yes");

        await Connection.SetChangeComplete(change.Id, true, CancellationToken.None);
        await TestServer.Until(async () => await Change(change.Id) is null);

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
        await TestServer.Until(async () => await Change(first.Id) is null && await Change(second.Id) is null);

        Assert.True(File.Exists(Path.Combine(folder, "first.txt")));
        Assert.True(File.Exists(Path.Combine(folder, "second.txt")));
        Assert.Equal(3, (await Subjects(workspace.Id)).Count);
        Assert.Empty(await Git(folder, "status", "--porcelain"));
    }

    [Fact]
    public async Task MainRefusesWorkTheWayItDoesInManagedAndMergeNeedsACleanMain()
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
        await TestServer.Until(async () => await Change(change.Id) is null);
        Assert.True(File.Exists(Path.Combine(folder, "feature.txt")));
    }

    private async Task<(WorkspaceInfo First, WorkspaceInfo Second)> Conflicting(Guid main)
    {
        WorkspaceInfo first = await Started(main, "write shared.txt one");
        WorkspaceInfo second = await Started(main, "write shared.txt two");
        await Connection.SetChangeComplete(first.Id, true, CancellationToken.None);
        await Connection.SetChangeComplete(second.Id, true, CancellationToken.None);
        await Connection.MergeChange(first.Id, CancellationToken.None);
        await TestServer.Until(async () => await Change(first.Id) is null);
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
        await TestServer.Until(async () => await Change(second.Id) is null, async () => (await Change(second.Id))?.Side?.Error ?? "still there");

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
        await TestServer.Until(async () => await Change(second.Id) is { Side: { IsMerging: false, Error: not null } });

        Assert.True((await Change(second.Id))!.Side!.IsComplete);
        Assert.Equal(head, await Git(folder, "rev-parse", "HEAD"));
        Assert.Equal("one\n", await File.ReadAllTextAsync(Path.Combine(folder, "shared.txt")));
        Assert.Empty(await Git(folder, "status", "--porcelain"));
        Assert.Equal("two\n", await File.ReadAllTextAsync(Path.Combine(second.Folder, "shared.txt")));
        await Idle(workspace.Id);
        resolves = true;

        await Connection.MergeChange(second.Id, CancellationToken.None);
        await TestServer.Until(async () => await Change(second.Id) is null, async () => (await Change(second.Id))?.Side?.Error ?? "still there");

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
        await TestServer.Until(() => Task.FromResult(conflicts == 1));

        await Refused(() => Connection.GitReset(workspace.Id, CancellationToken.None), "being merged");
        await Refused(() => Connection.SetChangeComplete(second.Id, false, CancellationToken.None), "being merged");

        release.Set();
        await TestServer.Until(async () => await Change(second.Id) is null);
        await NothingIsLeft(folder);
    }

    [Fact]
    public async Task AMergeTheServerWasStoppedInGoesOnAfterItStarts()
    {
        (WorkspaceInfo workspace, string folder) = await Project();
        (_, WorkspaceInfo second) = await Conflicting(workspace.Id);
        release.Reset();
        await Connection.MergeChange(second.Id, CancellationToken.None);
        await TestServer.Until(() => Task.FromResult(conflicts == 1));

        Task restarted = server.Restart();
        await Task.Delay(500);
        release.Set();
        await restarted;

        await TestServer.Until(async () => await Change(second.Id) is null, async () => (await Change(second.Id))?.Side?.Error ?? "still there");

        Assert.Equal("both\n", await File.ReadAllTextAsync(Path.Combine(folder, "shared.txt")));
        await NothingIsLeft(folder);
    }

    [Fact]
    public async Task LoopsAndSideSessionIntegrationAreRefused()
    {
        (WorkspaceInfo workspace, _) = await Project();

        await Refused(() => Connection.StartLoop(workspace.Id, new LoopSettings { Prompt = "again" }, CancellationToken.None), "Start a change");
        WorkspaceInfo change = await Started(workspace.Id, "write c.txt c");
        await Refused(() => Connection.IntegrateSideSession(change.Id, CancellationToken.None), "Changes take the place");
    }

    [Fact]
    public async Task ManagedIsRefusedWhileTheWorkspaceWorks()
    {
        (WorkspaceInfo workspace, _) = await Project();
        await Connection.SetTracking(workspace.Id, TrackingMode.Full, CancellationToken.None);
        release.Reset();
        await Connection.Prompt(workspace.Id, "hold on", CancellationToken.None);
        await TestServer.Until(async () => await Connection.GetWorkspaceState(workspace.Id, CancellationToken.None) == WorkspaceState.Working);
        WorkspaceSettings settings = await Connection.GetWorkspaceSettings(workspace.Id, CancellationToken.None);

        await Assert.ThrowsAsync<RemoteException>(() => Connection.SetTracking(workspace.Id, TrackingMode.Managed, CancellationToken.None));
        await Assert.ThrowsAsync<RemoteException>(() => Connection.SetWorkspaceSettings(workspace.Id, settings with { Tracking = TrackingMode.Managed }, CancellationToken.None));

        release.Set();
        await Idle(workspace.Id);
        Assert.Equal(TrackingMode.Managed, (await Connection.SetTracking(workspace.Id, TrackingMode.Managed, CancellationToken.None)).Tracking);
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
        await TestServer.Until(() => Task.FromResult(File.Exists(Path.Combine(folder, "free.txt"))));
        Assert.True(Directory.Exists(Path.Combine(folder, ".git")));
    }

    [Fact]
    public async Task DeletingAPendingChangeLeavesNothingOfIt()
    {
        (WorkspaceInfo workspace, string folder) = await Project();
        WorkspaceInfo change = await Started(workspace.Id, "write gone.txt soon");

        await Connection.DeleteSideSession(change.Id, CancellationToken.None);
        await TestServer.Until(async () => await Change(change.Id) is null);

        Assert.False(File.Exists(Path.Combine(folder, "gone.txt")));
        await NothingIsLeft(folder);
    }
}
