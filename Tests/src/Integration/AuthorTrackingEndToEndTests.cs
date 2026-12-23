namespace Markwardt.AutoRemote.Tests.Integration;

[Collection("Git")]
public sealed class AuthorTrackingEndToEndTests : IAsyncLifetime
{
    private readonly TempFolder temp = new();

    private readonly GitService git = new();

    private readonly GitPerson owner = new("Boss", "boss@example.com");

    private readonly GitPerson ada = new("Ada", "ada@example.com");

    private readonly GitPerson ben = new("Ben", "ben@example.com");

    private readonly ManualResetEventSlim loopMayEnd = new(true);

    private TestServer server = null!;

    private IServerConnection Connection => server.Connection;

    public async Task InitializeAsync()
    {
        server = await TestServer.Start(temp.Path, "server", guestsNeedNoMachine: true);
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

            if (words[0] == "commit")
            {
                // The AI's own git, which only has what the server's process would pass down to it.
                File.WriteAllText(Path.Combine(session.WorkspacePath!, words[1]), words[2] + "\n");
                Own(session.WorkspacePath!, "add", "-A");
                Own(session.WorkspacePath!, "commit", "--quiet", "-m", "AI made");
            }

            if (words[0] == "write")
            {
                File.WriteAllText(Path.Combine(session.WorkspacePath!, words[1]), words[2] + "\n");
            }

            return text.StartsWith("write loop.txt", StringComparison.Ordinal) ? Held() : [new PromptMessageEvent { Text = "done" }];
        };
    }

    private IEnumerable<PromptEvent> Held()
    {
        loopMayEnd.Wait(TimeSpan.FromSeconds(30));
        yield return new PromptMessageEvent { Text = "done" };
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

    private void Own(string folder, params string[] arguments)
    {
        ProcessStartInfo start = new("git", arguments) { WorkingDirectory = folder, RedirectStandardError = true };

        foreach ((string name, string value) in server.Agents.Environment)
        {
            start.Environment[name] = value;
        }

        using Process process = Process.Start(start)!;
        string error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, error);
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
        (string secret, IReadOnlyList<GuestKeyInfo> keys, _, _) = await Connection.CreateGuestKey(workspaceId, person.Name, person.Email, null, true, none);
        Assert.Contains(keys, key => key.Label == person.Name && key.Email == person.Email);
        return await new IServerConnection.Factory(new IMessageChannel.Factory(), Mock.Of<ILog>()).Connect(new ConnectionSettings { Host = "127.0.0.1", Port = server.Port, AccessKey = string.Empty, GuestKey = secret }, none);
    }

    private async Task<(TrackerClient Client, MemberInfo Member)> Developer(TrackerClient host, WorkspaceInfo workspace, GitPerson person, bool verified = true)
    {
        (TrackerClient client, MemberInfo member) = await TrackerClient.Member(server.Port, host, workspace, person.Name, person.Email, GuestLevel.Developer);

        if (verified)
        {
            await host.Ok(RemoteCommand.SetMemberVerified, workspace.Id, request => request with { MemberId = member.Id, Enabled = true });
        }

        return (client, member);
    }

    private Task<TrackerClient> Host() => TrackerClient.Connect(server.Port, new HandshakeRequest { AccessKey = "secret" });

    private async Task Idle(Guid id) => await TestServer.Until(async () => await Connection.GetWorkspaceState(id, CancellationToken.None) == WorkspaceState.Ready);

    private async Task<WorkspaceInfo?> Change(Guid id) => (await Connection.ListWorkspaces(CancellationToken.None)).Sessions.FirstOrDefault(session => session.Id == id);

    private async Task<GitCommit> Newest(Guid id, string subject)
    {
        GitCommit? newest = null;
        await TestServer.Until(async () => (newest = (await Connection.GetGitHistory(id, 0, null, CancellationToken.None)).Commits[0]).Subject == subject, () => Task.FromResult(newest?.Subject ?? "no commit"));
        return newest!;
    }

    private void Credited(GitCommit commit, GitPerson author, GitPerson committer, params GitPerson[] coAuthors)
    {
        Assert.Equal(author, new GitPerson(commit.Author, commit.AuthorEmail));
        Assert.Equal(committer, commit.Committer);
        Assert.Equal(coAuthors, commit.CoAuthors);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AMergedChangeCreditsItsStarterAndEveryoneWhoAddedToItOnceVerified(bool adaVerified)
    {
        CancellationToken none = CancellationToken.None;
        (WorkspaceInfo workspace, string folder) = await Project(TrackingMode.Managed);
        using TrackerClient host = await Host();
        using TrackerClient first = (await Developer(host, workspace, ada, adaVerified)).Client;
        using TrackerClient second = (await Developer(host, workspace, ben)).Client;

        WorkspaceInfo change = (await first.Ok(RemoteCommand.StartChange, workspace.Id, request => request with { Text = "write feature.txt hello" })).Workspace!;
        await TestServer.Until(async () => await Change(change.Id) is { Side.State: SideSessionState.Ready });
        await Idle(change.Id);
        await second.Ok(RemoteCommand.Prompt, change.Id, request => request with { Text = "write more.txt again" });
        await TestServer.Until(async () => File.Exists(Path.Combine(change.Folder, "more.txt")));
        await Idle(change.Id);
        await second.Ok(RemoteCommand.SetChangeComplete, change.Id, request => request with { Enabled = true });
        await Connection.MergeChange(change.Id, none);
        await TestServer.Until(async () => await Change(change.Id) is null, async () => (await Change(change.Id))?.Side?.Error ?? "still there");

        GitCommit commit = await Newest(workspace.Id, "Add the feature");

        // An account nobody verified is not named; those who are stand in for it.
        if (adaVerified)
        {
            Credited(commit, ada, owner, ben);
            Assert.Equal("Ada <ada@example.com>|Boss <boss@example.com>", await Git(folder, "log", "-1", "--format=%an <%ae>|%cn <%ce>"));
            Assert.Equal("Co-authored-by: Ben <ben@example.com>", await Git(folder, "log", "-1", "--format=%b"));
        }
        else
        {
            Credited(commit, ben, owner);
            Assert.DoesNotContain("ada@example.com", await Git(folder, "log", "--format=%an <%ae> %cn <%ce> %B"));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WithAutoMergeOnAnAccountThatMarksAChangeCompleteIsItsCommitterOnceVerified(bool verified)
    {
        CancellationToken none = CancellationToken.None;
        (WorkspaceInfo workspace, _) = await Project(TrackingMode.Managed);
        WorkspaceSettings settings = await Connection.GetWorkspaceSettings(workspace.Id, none);
        await Connection.SetWorkspaceSettings(workspace.Id, settings with { AutoMerge = AutoMergeMode.On }, none);
        using TrackerClient host = await Host();
        using TrackerClient developer = (await Developer(host, workspace, ada, verified)).Client;
        WorkspaceInfo change = await Connection.StartChange(workspace.Id, "write auto.txt yes", none);
        await TestServer.Until(async () => await Change(change.Id) is { Side.State: SideSessionState.Ready });
        await Idle(change.Id);

        await developer.Ok(RemoteCommand.SetChangeComplete, change.Id, request => request with { Enabled = true });
        await TestServer.Until(async () => await Change(change.Id) is null);

        Credited(await Newest(workspace.Id, "Add the feature"), owner, verified ? ada : owner);
    }

    [Fact]
    public async Task InFullModeCommitsCreditThoseWhoseWorkTheyHold()
    {
        CancellationToken none = CancellationToken.None;
        (WorkspaceInfo workspace, string folder) = await Project(TrackingMode.Full);
        await using IServerConnection guest = await Guest(workspace.Id, ada);

        await guest.Prompt(workspace.Id, "write guest.txt 1", none);
        await TestServer.Until(() => Task.FromResult(File.Exists(Path.Combine(folder, "guest.txt"))));
        await Idle(workspace.Id);
        await Connection.QueueInput(workspace.Id, new() { Text = "write owner.txt 2" }, null, none);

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

        // It was brought in by itself once its work was over.
        Assert.Null(Assert.Single((await Connection.GetHistory(workspace.Id, null, null, null, none)).Messages, message => message.Role == MessageRole.User).Sender);
    }

    [Fact]
    public async Task BringingInByHandNamesWhoAsked()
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

        WorkspaceInfo side = await guest.CreateSideSession(workspace.Id, "fix", SideSessionStart.Commit, "write side.txt made", false, none);

        await TestServer.Until(() => Task.FromResult(File.Exists(Path.Combine(side.Folder, "side.txt"))));
        await Idle(side.Id);

        await Connection.IntegrateSideSession(side.Id, none);

        ChatMessage? asked = null;
        await TestServer.Until(async () => (asked = (await Connection.GetHistory(workspace.Id, null, null, null, none)).Messages.FirstOrDefault(message => message.Role == MessageRole.User)) is not null);
        Assert.Equal(owner.Name, asked!.Sender);
    }

    [Fact]
    public async Task AQuestionThatChangesNothingEarnsNoCredit()
    {
        CancellationToken none = CancellationToken.None;
        (WorkspaceInfo workspace, string folder) = await Project(TrackingMode.Full);
        await using IServerConnection guest = await Guest(workspace.Id, ada);
        await File.WriteAllTextAsync(Path.Combine(folder, "hand.txt"), "1\n");

        await guest.Prompt(workspace.Id, "what is this?", none);
        await Idle(workspace.Id);
        await Connection.QueueInput(workspace.Id, new() { Text = "write owner.txt 2" }, null, none);

        Credited(await Newest(workspace.Id, "Save the work"), owner, owner);
    }

    [Fact]
    public async Task WhatTheAiCommitsItselfCreditsThoseWhoseWorkItIsAndTheRepositorysHooksStillRun()
    {
        CancellationToken none = CancellationToken.None;
        (WorkspaceInfo workspace, string folder) = await Project(TrackingMode.Full);
        string hook = Path.Combine(folder, ".git", "hooks", "commit-msg");
        await File.WriteAllTextAsync(hook, "#!/bin/sh\necho 'Checked-by: repository' >> \"$1\"\n");

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        await using IServerConnection guest = await Guest(workspace.Id, ada);
        await Connection.Prompt(workspace.Id, "write owner.txt 1", none);
        await TestServer.Until(() => Task.FromResult(File.Exists(Path.Combine(folder, "owner.txt"))));
        await Idle(workspace.Id);

        await guest.Prompt(workspace.Id, "commit guest.txt 2", none);

        Credited(await Newest(workspace.Id, "AI made"), owner, ada, ada);
        Assert.Contains("Checked-by: repository", await Git(folder, "log", "-1", "--format=%B"));
        Assert.Equal("Machine", await Git(folder, "config", "--local", "user.name"));
    }

    [Fact]
    public async Task MessagesAndActivityNameTheGuestWhoSentThem()
    {
        CancellationToken none = CancellationToken.None;
        (WorkspaceInfo workspace, _) = await Project(TrackingMode.Full);
        await using IServerConnection guest = await Guest(workspace.Id, ada);

        await guest.Prompt(workspace.Id, "write guest.txt 1", none);
        await Idle(workspace.Id);
        await Connection.Prompt(workspace.Id, "write owner.txt 2", none);
        await Idle(workspace.Id);
        await guest.QueueInput(workspace.Id, new() { Text = "write queued.txt 3", AutoCommit = false }, null, none);
        await TestServer.Until(async () => (await Connection.GetActivity(workspace.Id, null, 50, none)).Entries.Count(entry => entry.Text == "write queued.txt 3") > 0);

        ChatHistory history = await Connection.GetHistory(workspace.Id, null, null, null, none);
        Assert.Equal([ada.Name, owner.Name, ada.Name], history.Messages.Where(message => message.Role == MessageRole.User).Select(message => message.Sender));
        Assert.Equal(ada.Name, (await Connection.GetActivity(workspace.Id, null, 50, none)).Entries.First(entry => entry.Text == "write queued.txt 3").Sender);

        // The AI is told the same, the queued message too.
        FakePrompt[] asked = [.. server.Prompter.Sessions.SelectMany(session => session.Prompts)];
        Assert.Contains(asked, prompt => prompt.Text.StartsWith("write guest.txt 1", StringComparison.Ordinal) && prompt.Notes.Any(note => note.EndsWith($"was sent by {ada.Name} (a guest).", StringComparison.Ordinal)));
        Assert.Contains(asked, prompt => prompt.Text.StartsWith("write owner.txt 2", StringComparison.Ordinal) && prompt.Notes.Any(note => note.EndsWith($"was sent by {owner.Name} (the owner).", StringComparison.Ordinal)));
        Assert.Contains(asked, prompt => prompt.Text.StartsWith("write queued.txt 3", StringComparison.Ordinal) && prompt.Notes.Any(note => note.EndsWith($"was sent by {ada.Name} (a guest).", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task WhatPeopleDoThemselvesShowsInTheActivityWithWhoDidIt()
    {
        CancellationToken none = CancellationToken.None;
        (WorkspaceInfo workspace, _) = await Project(TrackingMode.Full);
        await using IServerConnection guest = await Guest(workspace.Id, ada);

        await guest.GitCreateBranch(workspace.Id, "feature", none);
        await Idle(workspace.Id);
        await Assert.ThrowsAnyAsync<Exception>(() => guest.GitCreateBranch(workspace.Id, "feature", none));
        await Connection.GitCheckout(workspace.Id, "main", false, none);
        await Idle(workspace.Id);
        await Connection.GitDeleteBranch(workspace.Id, "feature", none);

        ActivityEntry[] entries = [];
        await TestServer.Until(async () => (entries = [.. (await Connection.GetActivity(workspace.Id, null, 50, none)).Entries.Where(entry => entry.Source == ActivitySource.Git)]).Length >= 3);
        Assert.Equal([("Created branch feature", ada.Name), ("Checked out main", owner.Name), ("Deleted branch feature", owner.Name)], entries.OrderBy(entry => entry.StartedAt).Select(entry => (entry.Title, entry.Sender!)));
    }

    [Fact]
    public async Task AKeysNewNameAndEmailCreditWhatItsGuestDoesNext()
    {
        CancellationToken none = CancellationToken.None;
        (WorkspaceInfo workspace, string folder) = await Project(TrackingMode.Full);
        await using IServerConnection guest = await Guest(workspace.Id, ada);
        GuestKeyInfo key = Assert.Single(await Connection.ListGuestKeys(workspace.Id, none));
        GitPerson renamed = new("Ada L", "ada@new.example.com");
        await Assert.ThrowsAsync<RemoteException>(() => guest.UpdateGuestKey(workspace.Id, key.Id, "Other", "other@example.com", none));
        await Assert.ThrowsAsync<RemoteException>(() => Connection.UpdateGuestKey(workspace.Id, key.Id, "Ada L", "no", none));

        Assert.Contains(await Connection.UpdateGuestKey(workspace.Id, key.Id, renamed.Name, renamed.Email, none), found => found.Label == renamed.Name && found.Email == renamed.Email);
        await File.WriteAllTextAsync(Path.Combine(folder, "b.txt"), "2\n");
        await guest.GitCommit(workspace.Id, "Renamed", none);

        Credited(await Newest(workspace.Id, "Renamed"), renamed, renamed);
    }

    [Fact]
    public async Task TheServersNameAndEmailApplyWhereAWorkspaceSetsNone()
    {
        CancellationToken none = CancellationToken.None;
        (WorkspaceInfo workspace, string folder) = await Project(TrackingMode.Full);
        GitPerson everywhere = new("Server Owner", "server@example.com");
        await Connection.SetAiEnvironment((await Connection.GetAiEnvironment(none)) with { CommitName = everywhere.Name, CommitEmail = everywhere.Email }, none);
        WorkspaceSettings settings = await Connection.GetWorkspaceSettings(workspace.Id, none);
        Assert.Equal((everywhere.Name, everywhere.Email), (settings.GlobalCommitName, settings.GlobalCommitEmail));
        await Connection.SetWorkspaceSettings(workspace.Id, settings with { CommitName = null, CommitEmail = null }, none);
        await File.WriteAllTextAsync(Path.Combine(folder, "b.txt"), "2\n");

        await Connection.GitCommit(workspace.Id, "Everywhere", none);

        Credited(await Newest(workspace.Id, "Everywhere"), everywhere, everywhere);
    }

    [Fact]
    public async Task AnOwnersPromptDuringAGuestsLoopDoesNotTakeItsPlace()
    {
        CancellationToken none = CancellationToken.None;
        (WorkspaceInfo workspace, string folder) = await Project(TrackingMode.Full);
        await using IServerConnection guest = await Guest(workspace.Id, ada);
        loopMayEnd.Reset();
        await guest.StartLoop(workspace.Id, new LoopSettings { Prompt = "write loop.txt 1", Condition = LoopCondition.Runs, Runs = 1, AutoCommit = true }, none);
        await TestServer.Until(() => Task.FromResult(File.Exists(Path.Combine(folder, "loop.txt"))));

        await Connection.Prompt(workspace.Id, "what is it doing?", none);
        loopMayEnd.Set();

        Credited(await Newest(workspace.Id, "Save the work"), ada, owner);
    }

    [Fact]
    public async Task InAWorkspaceWithNoGuestKeyNothingIsNamed()
    {
        CancellationToken none = CancellationToken.None;
        (WorkspaceInfo workspace, _) = await Project(TrackingMode.Full);
        await Connection.Prompt(workspace.Id, "write owner.txt 1", none);
        await Idle(workspace.Id);
        await Connection.PauseWorkspace(workspace.Id, none);
        await Connection.QueueInput(workspace.Id, new() { Text = "write queued.txt 2", AutoCommit = false }, null, none);

        Assert.All((await Connection.GetHistory(workspace.Id, null, null, null, none)).Messages, message => Assert.Null(message.Sender));
        Assert.All((await Connection.GetActivity(workspace.Id, null, 50, none)).Entries, entry => Assert.Null(entry.Sender));
        Assert.Null(Assert.Single(await Connection.GetSavedInputs(workspace.Id, none)).Sender);
    }

    [Fact]
    public async Task WithAGuestKeyTheOwnerIsNamedTooAndAfterItIsRevokedNobodyIs()
    {
        CancellationToken none = CancellationToken.None;
        (WorkspaceInfo workspace, _) = await Project(TrackingMode.Full);
        await Connection.Prompt(workspace.Id, "write before.txt 1", none);
        await Idle(workspace.Id);
        await using IServerConnection guest = await Guest(workspace.Id, ada);
        List<RemoteEvent> heard = [];
        Connection.EventReceived += remoteEvent =>
        {
            lock (heard)
            {
                heard.Add(remoteEvent);
            }
        };

        await Connection.Prompt(workspace.Id, "write owner.txt 2", none);
        await Idle(workspace.Id);
        await Connection.PauseWorkspace(workspace.Id, none);
        await Connection.QueueInput(workspace.Id, new() { Text = "write queued.txt 3", AutoCommit = false }, null, none);

        ChatHistory history = await Connection.GetHistory(workspace.Id, null, null, null, none);
        Assert.Equal([owner.Name, owner.Name], history.Messages.Where(message => message.Role == MessageRole.User).Select(message => message.Sender));
        ChatMessage pause = Assert.Single(history.Messages, message => message.IsPause);
        Assert.Equal((owner.Name, "Paused."), (pause.Sender, pause.Text));
        ActivityEntry paused = Assert.Single((await Connection.GetActivity(workspace.Id, null, 50, none)).Entries, entry => entry.Source == ActivitySource.UserPause);
        Assert.Equal((owner.Name, "Paused."), (paused.Sender, paused.Title));
        Assert.Equal(owner.Name, Assert.Single(await Connection.GetSavedInputs(workspace.Id, none)).Sender?.Name);
        await TestServer.Until(() =>
        {
            lock (heard)
            {
                return Task.FromResult(heard.Any(remoteEvent => remoteEvent.Message is { Role: MessageRole.User, Sender: "Boss" }));
            }
        });

        await Connection.RevokeGuestKey(workspace.Id, Assert.Single(await Connection.ListGuestKeys(workspace.Id, none)).Id, none);

        ChatHistory after = await Connection.GetHistory(workspace.Id, null, null, null, none);
        Assert.All(after.Messages, message => Assert.Null(message.Sender));
        Assert.Equal("Paused by you.", Assert.Single(after.Messages, message => message.IsPause).Text);
        Assert.Null(Assert.Single(await Connection.GetSavedInputs(workspace.Id, none)).Sender);
    }

    [Fact]
    public async Task WhatHappensByItselfHasNoName()
    {
        CancellationToken none = CancellationToken.None;
        (WorkspaceInfo workspace, _) = await Project(TrackingMode.Full);
        await using IServerConnection guest = await Guest(workspace.Id, ada);

        await Connection.QueueInput(workspace.Id, new() { Text = "write owner.txt 1" }, null, none);
        await Newest(workspace.Id, "Save the work");
        await Idle(workspace.Id);

        ChatHistory history = await Connection.GetHistory(workspace.Id, null, null, null, none);
        Assert.Null(Assert.Single(history.Messages, message => message.IsCommit).Sender);
        Assert.Equal(owner.Name, Assert.Single(history.Messages, message => message.Role == MessageRole.User).Sender);
    }

    [Fact]
    public async Task TheFirstTaskOfASideSessionNamesWhoMadeIt()
    {
        CancellationToken none = CancellationToken.None;
        (WorkspaceInfo workspace, _) = await Project(TrackingMode.Full);
        await using IServerConnection guest = await Guest(workspace.Id, ada);

        WorkspaceInfo mine = await Connection.CreateSideSession(workspace.Id, "mine", SideSessionStart.Commit, "write mine.txt 1", false, none);
        WorkspaceInfo theirs = await guest.CreateSideSession(workspace.Id, "theirs", SideSessionStart.Commit, "write theirs.txt 2", false, none);

        foreach ((WorkspaceInfo session, string name) in new[] { (mine, owner.Name), (theirs, ada.Name) })
        {
            ChatMessage? task = null;
            await TestServer.Until(async () => (task = (await Connection.GetHistory(session.Id, null, null, null, none)).Messages.FirstOrDefault(message => message.Role == MessageRole.User)) is not null);
            Assert.Equal(name, task!.Sender);
        }
    }
}

