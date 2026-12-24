namespace Markwardt.AutoRemote.Tests.Integration;

[Collection("Git")]
public sealed class TrackerEndToEndTests : IAsyncLifetime
{
    private readonly TempFolder temp = new();

    private readonly GitService git = new();

    private readonly List<TrackerClient> clients = [];

    private readonly ManualResetEventSlim release = new(true);

    private TestServer server = null!;

    private IServerConnection Connection => server.Connection;

    public async Task InitializeAsync()
    {
        server = await TestServer.Start(temp.Path, "server", guestsNeedNoMachine: true);
        server.Ai = Work;
    }

    public async Task DisposeAsync()
    {
        release.Set();

        foreach (TrackerClient client in clients)
        {
            client.Dispose();
        }

        await server.DisposeAsync();
        release.Dispose();
        temp.Dispose();
    }

    private IEnumerable<PromptEvent> Work(FakePromptSession session, FakePrompt prompt)
    {
        string text = prompt.Text.Split("\n\n[Auto Remote]\n")[0];

        if (text.StartsWith("Write a title", StringComparison.Ordinal) || text.StartsWith("This session is making a change", StringComparison.Ordinal))
        {
            return [new PromptMessageEvent { Text = "Greet the user" }];
        }

        if (text.StartsWith("Write a git commit message", StringComparison.Ordinal))
        {
            return [new PromptMessageEvent { Text = "Save the work" }];
        }

        if (text.Contains("hold", StringComparison.Ordinal))
        {
            release.Wait(TimeSpan.FromSeconds(20));
        }

        if (text.Contains("greeting", StringComparison.Ordinal))
        {
            File.WriteAllText(Path.Combine(session.WorkspacePath!, "greeting.txt"), "hello\n");
        }

        return [new PromptMessageEvent { Text = $"Done: {text}" }];
    }

    private async Task<(WorkspaceInfo Workspace, string Folder)> Project()
    {
        string folder = temp.Combine("project");
        Directory.CreateDirectory(folder);

        foreach (string[] arguments in (string[][])[["init", "--quiet", "--initial-branch=main"], ["commit", "--quiet", "--allow-empty", "-m", "first"]])
        {
            GitOutput result = await git.Run(folder, ["-c", "user.name=t", "-c", "user.email=t@t", .. arguments], CancellationToken.None);
            Assert.True(result.ExitCode == 0, result.Error);
        }

        WorkspaceInfo workspace = await Connection.CreateWorkspace(folder, AiService.Local, null, null, CancellationToken.None);
        return (await Connection.SetTracking(workspace.Id, TrackingMode.Managed, CancellationToken.None), folder);
    }

    private async Task<TrackerClient> Join(HandshakeRequest handshake)
    {
        TrackerClient client = await TrackerClient.Connect(server.Port, handshake);
        clients.Add(client);
        return client;
    }

    private Task<TrackerClient> Owner() => Join(new HandshakeRequest { AccessKey = "secret" });

    private Task<TrackerClient> Visitor(WorkspaceInfo workspace, string name = "Sam") => Join(new HandshakeRequest { AccessKey = string.Empty, Link = workspace.LinkName, Visitor = $"{name}-0123456789abcdef" });

    private Task AllowAnonymous(TrackerClient owner, Guid workspace) => owner.Ok(RemoteCommand.SetAccountSettings, workspace, request => request with { Accounts = new AccountSettings { Anonymous = AnonymousAccess.Create } });

    private async Task<(TrackerClient Client, MemberInfo Member)> Member(TrackerClient owner, WorkspaceInfo workspace, string name, GuestLevel level)
    {
        (TrackerClient client, MemberInfo member) = await TrackerClient.Member(server.Port, owner, workspace, name, $"{name}@example.com", level);
        clients.Add(client);
        return (client, member);
    }

    private async Task<ChangeDetail> Until(TrackerClient client, Guid workspace, Guid change, Func<ChangeDetail, bool> ready)
    {
        ChangeDetail detail = null!;
        await TestServer.Until(
            async () => ready(detail = (await client.Ok(RemoteCommand.GetChange, workspace, request => request with { ChangeId = change })).Change!),
            () => System.Threading.Tasks.Task.FromResult($"{detail.Summary.Status}, {detail.Error}, {detail.Work.Count} entries"));
        return detail;
    }

    private async Task<ChangeDetail> Write(TrackerClient client, Guid workspace, ChangeDetail change, int index, string text)
    {
        PreparedPrompt prompt = change.Prompts[index];
        await client.Ok(RemoteCommand.EditPreparedPrompt, workspace, request => request with { ChangeId = change.Summary.Id, PromptId = prompt.Id, Revision = prompt.Revision, Splice = new TextSplice { Start = 0, Length = prompt.Text.Length, Text = text } });
        return (await client.Ok(RemoteCommand.GetChange, workspace, request => request with { ChangeId = change.Summary.Id })).Change!;
    }

    [Fact]
    public async Task AChangeReportedByAVisitorIsSentWorkedMarkedCompleteAndMerged()
    {
        (WorkspaceInfo workspace, string folder) = await Project();
        TrackerClient owner = await Owner();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Visitor(workspace));
        await AllowAnonymous(owner, workspace.Id);
        TrackerClient visitor = await Visitor(workspace);
        Assert.True(visitor.Identity!.IsAnonymous);
        Assert.NotNull(visitor.Identity.Look);
        Assert.Equal(GuestLevel.Reporter, visitor.Identity.Level);

        ChangeDetail reported = (await visitor.Ok(RemoteCommand.CreateChange, workspace.Id, request => request with { Name = "Say hello", Text = "add a greeting" })).Change!;

        Assert.Equal(ChangeStatus.Open, reported.Summary.Status);
        Assert.False(reported.Summary.Reporter.IsVerified);
        Assert.Equal(("Anonymous", visitor.Identity.Look), (reported.Summary.Reporter.Name, reported.Summary.Reporter.Look));
        Assert.True(Assert.Single(reported.Prompts).CanEdit);
        Assert.Empty(reported.Collaborators);
        await visitor.Refused(RemoteCommand.SendPreparedPrompt, workspace.Id, request => request with { ChangeId = reported.Summary.Id, PromptId = reported.Prompts[0].Id, Revision = 0 }, "Sign in");
        await visitor.Refused(RemoteCommand.ListWorkspaces, workspace.Id, request => request, "Sign in");
        await visitor.Refused(RemoteCommand.GetHistory, workspace.Id, request => request, "Sign in");

        (TrackerClient developer, _) = await Member(owner, workspace, "Dev", GuestLevel.Developer);
        ChangeDetail seen = (await developer.Ok(RemoteCommand.GetChange, workspace.Id, request => request with { ChangeId = reported.Summary.Id })).Change!;
        ChangeDetail changed = await Write(visitor, workspace.Id, reported, 0, "add a greeting file");
        await developer.Refused(RemoteCommand.SendPreparedPrompt, workspace.Id, request => request with { ChangeId = seen.Summary.Id, PromptId = seen.Prompts[0].Id, Revision = seen.Prompts[0].Revision }, "changed since");

        await developer.Ok(RemoteCommand.SendPreparedPrompt, workspace.Id, request => request with { ChangeId = changed.Summary.Id, PromptId = changed.Prompts[0].Id, Revision = changed.Prompts[0].Revision });
        ChangeDetail ready = await Until(developer, workspace.Id, reported.Summary.Id, change => change.Summary.Status == ChangeStatus.Ready && change.Work.Count >= 2);

        Assert.Empty(ready.Prompts);
        Assert.NotNull(ready.SessionId);
        TrackerBoard listed = (await developer.Ok(RemoteCommand.ListChanges, workspace.Id, request => request)).Board!;
        Assert.Equal((workspace.LinkName, ready.SessionId), (listed.LinkName, Assert.Single(listed.Changes).SessionId));
        Assert.Equal("add a greeting file", ready.Work[0].Text);
        Assert.Equal("Dev", ready.Work[0].Sender);
        Assert.Contains(ready.Work, entry => entry.Role == MessageRole.Assistant && entry.Text == "Done: add a greeting file");
        Assert.Single((await visitor.Ok(RemoteCommand.ListChanges, workspace.Id, request => request)).Board!.Changes);
        Assert.All(visitor.Events, heard => Assert.True(heard.Kind is RemoteEventKind.TrackerChanged or RemoteEventKind.PreparedPromptEdited));

        await developer.Ok(RemoteCommand.SetChangeComplete, ready.SessionId!.Value, request => request with { Enabled = true });
        await Until(developer, workspace.Id, reported.Summary.Id, change => change.Summary.Status == ChangeStatus.Complete);
        await developer.Ok(RemoteCommand.MergeChange, ready.SessionId.Value, request => request);
        ChangeDetail done = await Until(developer, workspace.Id, reported.Summary.Id, change => change.Summary.Status == ChangeStatus.Done);

        Assert.True(File.Exists(Path.Combine(folder, "greeting.txt")));
        // Neither someone without an account nor an unverified account is named in the history.
        string log = (await git.Run(folder, ["log", "--format=%an <%ae> %cn <%ce> %B"], CancellationToken.None)).Output;
        Assert.DoesNotContain("dev@example.com", log);
        Assert.DoesNotContain("Anonymous", log);
        Assert.Null(done.SessionId);
        Assert.Null(done.Summary.SessionId);
        Assert.Equal("add a greeting file", done.Work[0].Text);
        Assert.Contains(done.Work, entry => entry.Role == MessageRole.Assistant);
        await developer.Refused(RemoteCommand.AddPreparedPrompt, workspace.Id, request => request with { ChangeId = reported.Summary.Id }, "merged");
    }

    [Fact]
    public async Task ASecondPromptWaitsItsTurnAndAChangeCanBeDeleted()
    {
        (WorkspaceInfo workspace, _) = await Project();
        TrackerClient owner = await Owner();
        release.Reset();
        ChangeDetail change = (await owner.Ok(RemoteCommand.CreateChange, workspace.Id, request => request with { Name = "Two steps", Text = "hold on" })).Change!;
        change = (await owner.Ok(RemoteCommand.AddPreparedPrompt, workspace.Id, request => request with { ChangeId = change.Summary.Id })).Change!;
        change = await Write(owner, workspace.Id, change, 1, "then more");

        await owner.Ok(RemoteCommand.SendPreparedPrompt, workspace.Id, request => request with { ChangeId = change.Summary.Id, PromptId = change.Prompts[0].Id, Revision = change.Prompts[0].Revision });
        await Until(owner, workspace.Id, change.Summary.Id, found => found.Summary.Status == ChangeStatus.Working && found.SessionId is not null);
        await owner.Ok(RemoteCommand.SendPreparedPrompt, workspace.Id, request => request with { ChangeId = change.Summary.Id, PromptId = change.Prompts[1].Id, Revision = change.Prompts[1].Revision });
        ChangeDetail waiting = await Until(owner, workspace.Id, change.Summary.Id, found => found.Work.Any(entry => entry.IsQueued));
        Assert.Equal("then more", waiting.Work.Single(entry => entry.IsQueued).Text);

        release.Set();
        await Until(owner, workspace.Id, change.Summary.Id, found => found.Summary.Status == ChangeStatus.Ready && found.Work.Any(entry => entry.Text == "Done: then more"));

        await owner.Ok(RemoteCommand.DeleteChange, workspace.Id, request => request with { ChangeId = change.Summary.Id });
        Assert.Empty((await owner.Ok(RemoteCommand.ListChanges, workspace.Id, request => request)).Board!.Changes);
        Assert.Empty((await Connection.ListWorkspaces(CancellationToken.None)).Sessions);
    }

    [Fact]
    public async Task APromptSentAsALoopKeepsTheChangeLoopingUntilItIsEnded()
    {
        (WorkspaceInfo workspace, _) = await Project();
        TrackerClient owner = await Owner();
        ChangeDetail change = (await owner.Ok(RemoteCommand.CreateChange, workspace.Id, request => request with { Name = "Keep at it", Text = "look around" })).Change!;
        LoopSettings repeated = new() { Prompt = string.Empty, Condition = LoopCondition.Runs, Runs = 3, IntervalSeconds = 3600 };

        await owner.Ok(RemoteCommand.SendPreparedPrompt, workspace.Id, request => request with { ChangeId = change.Summary.Id, PromptId = change.Prompts[0].Id, Revision = 0, Loop = repeated });
        ChangeDetail looping = await Until(owner, workspace.Id, change.Summary.Id, found => found.Loop is { Runs: 1, IsRunning: false } && found.Work.Count >= 2);

        Assert.Equal((ChangeStatus.Looping, "look around"), (looping.Summary.Status, looping.Loop!.Settings.Prompt));
        Guid session = looping.SessionId!.Value;
        await owner.Refused(RemoteCommand.SetChangeComplete, session, request => request with { Enabled = true }, "");

        await owner.Ok(RemoteCommand.CancelLoop, session, request => request);
        await Until(owner, workspace.Id, change.Summary.Id, found => found.Summary.Status == ChangeStatus.Ready && found.Loop is null);
        await TestServer.Until(async () => await Connection.GetWorkspaceState(session, CancellationToken.None) == WorkspaceState.Ready);

        await owner.Ok(RemoteCommand.CloseChange, workspace.Id, request => request with { ChangeId = change.Summary.Id, Text = "no" });
        await owner.Refused(RemoteCommand.Prompt, session, request => request with { Text = "more" }, "closed");
        await owner.Refused(RemoteCommand.SetChangeComplete, session, request => request with { Enabled = true }, "closed");
        await owner.Ok(RemoteCommand.ReopenChange, workspace.Id, request => request with { ChangeId = change.Summary.Id });
        await owner.Ok(RemoteCommand.SetChangeComplete, session, request => request with { Enabled = true });
        await owner.Refused(RemoteCommand.Prompt, session, request => request with { Text = "more" }, "incomplete");

        change = (await owner.Ok(RemoteCommand.AddPreparedPrompt, workspace.Id, request => request with { ChangeId = change.Summary.Id })).Change!;
        change = await Write(owner, workspace.Id, change, 0, "and more");
        await owner.Refused(RemoteCommand.SendPreparedPrompt, workspace.Id, request => request with { ChangeId = change.Summary.Id, PromptId = change.Prompts[0].Id, Revision = change.Prompts[0].Revision }, "incomplete");
    }

    [Fact]
    public async Task AChangeMarkedBeforeItsFirstPromptIsCompletedAndMergedByItself()
    {
        (WorkspaceInfo workspace, _) = await Project();
        TrackerClient owner = await Owner();
        (TrackerClient reporter, _) = await Member(owner, workspace, "Rae", GuestLevel.Reporter);
        ChangeDetail change = (await owner.Ok(RemoteCommand.CreateChange, workspace.Id, request => request with { Name = "By itself", Text = "look around" })).Change!;

        await reporter.Refused(RemoteCommand.SetChangeAutoComplete, workspace.Id, request => request with { ChangeId = change.Summary.Id, Enabled = true }, "Reporter");
        Assert.True((await owner.Ok(RemoteCommand.SetChangeAutoComplete, workspace.Id, request => request with { ChangeId = change.Summary.Id, Enabled = true })).Change!.AutoComplete);
        ChangeDetail marked = (await owner.Ok(RemoteCommand.SetChangeAutoMerge, workspace.Id, request => request with { ChangeId = change.Summary.Id, Enabled = true })).Change!;
        Assert.Equal((true, true, (Guid?)null), (marked.AutoComplete, marked.AutoMerge, marked.SessionId));

        await owner.Ok(RemoteCommand.SendPreparedPrompt, workspace.Id, request => request with { ChangeId = change.Summary.Id, PromptId = change.Prompts[0].Id, Revision = 0 });

        ChangeDetail done = await Until(owner, workspace.Id, change.Summary.Id, found => found.Summary.Status == ChangeStatus.Done);
        Assert.Equal((true, true), (done.AutoComplete, done.AutoMerge));
    }

    [Fact]
    public async Task ChangesAreTrackedFollowedSearchedDeclinedAndModerated()
    {
        (WorkspaceInfo workspace, _) = await Project();
        TrackerClient owner = await Owner();
        await AllowAnonymous(owner, workspace.Id);
        TrackerClient visitor = await Visitor(workspace);
        (TrackerClient reporter, _) = await Member(owner, workspace, "Rae", GuestLevel.Reporter);
        UploadedFile file = new() { Name = "log.txt", Data = Convert.ToBase64String(Encoding.UTF8.GetBytes("trace")) };

        await visitor.Refused(RemoteCommand.CreateChange, workspace.Id, request => request with { Name = "With a file", Files = [file] }, "Sign in");
        Guid first = (await reporter.Ok(RemoteCommand.CreateChange, workspace.Id, request => request with { Name = "Crash", Text = "it crashes", Files = [file] })).Change!.Summary.Id;
        Guid second = (await visitor.Ok(RemoteCommand.CreateChange, workspace.Id, request => request with { Name = "Same crash" })).Change!.Summary.Id;

        TrackerFile attached = Assert.Single((await visitor.Ok(RemoteCommand.GetChange, workspace.Id, request => request with { ChangeId = first })).Change!.Files);
        UploadedFile read = (await visitor.Ok(RemoteCommand.GetChangeFile, workspace.Id, request => request with { ChangeId = first, FileId = attached.Id })).File!;
        Assert.Equal(("log.txt", "trace"), (read.Name, Encoding.UTF8.GetString(Convert.FromBase64String(read.Data))));
        Assert.Equal([first], (await visitor.Ok(RemoteCommand.SearchChanges, workspace.Id, request => request with { Text = "it crashes" })).ChangeIds!);

        await visitor.Refused(RemoteCommand.TrackChange, workspace.Id, request => request with { ChangeId = first, Enabled = true }, "Sign in");
        await reporter.Ok(RemoteCommand.TrackChange, workspace.Id, request => request with { ChangeId = first, Enabled = true });
        TrackerBoard listed = (await reporter.Ok(RemoteCommand.ListChanges, workspace.Id, request => request)).Board!;
        Assert.Equal((first, true), (listed.Changes[0].Id, listed.Changes[0].IsTracked));

        await reporter.Refused(RemoteCommand.CloseChange, workspace.Id, request => request with { ChangeId = second, DuplicateOf = first }, "Reporter");
        await owner.Ok(RemoteCommand.CloseChange, workspace.Id, request => request with { ChangeId = second, DuplicateOf = first });
        ChangeDetail duplicate = (await visitor.Ok(RemoteCommand.GetChange, workspace.Id, request => request with { ChangeId = second })).Change!;
        Assert.Equal((ChangeStatus.Duplicate, "Crash", true), (duplicate.Summary.Status, duplicate.DuplicateTitle, duplicate.Summary.IsUnread));
        await visitor.Ok(RemoteCommand.SeeChange, workspace.Id, request => request with { ChangeId = second });
        Assert.All((await visitor.Ok(RemoteCommand.ListChanges, workspace.Id, request => request)).Board!.Changes, change => Assert.False(change.IsUnread));
        await owner.Ok(RemoteCommand.ReopenChange, workspace.Id, request => request with { ChangeId = second });

        ChangeDetail commented = (await visitor.Ok(RemoteCommand.CommentChange, workspace.Id, request => request with { ChangeId = first, Text = "spam" })).Change!;
        Guid comment = Assert.Single(commented.Comments).Id;
        await reporter.Refused(RemoteCommand.DeleteComment, workspace.Id, request => request with { ChangeId = first, CommentId = comment }, "Reporter");
        await reporter.Refused(RemoteCommand.BlockVisitor, workspace.Id, request => request with { ChangeId = first, CommentId = comment }, "Reporter");
        await owner.Ok(RemoteCommand.BlockVisitor, workspace.Id, request => request with { ChangeId = first, CommentId = comment });
        await visitor.Closed();
        TrackerClient again = await Visitor(workspace);
        Assert.False(again.Identity!.CanWrite);
        await again.Refused(RemoteCommand.CommentChange, workspace.Id, request => request with { ChangeId = first, Text = "more" }, "Sign in");
        Assert.Empty((await owner.Ok(RemoteCommand.DeleteComment, workspace.Id, request => request with { ChangeId = first, CommentId = comment })).Change!.Comments);

        AccountDirectory directory = (await owner.Ok(RemoteCommand.ListMembers, workspace.Id, request => request)).Accounts!;
        BlockedVisitor blocked = Assert.Single(directory.Blocked);
        directory = (await owner.Ok(RemoteCommand.UnblockVisitor, workspace.Id, request => request with { BlockId = blocked.Id })).Accounts!;
        Assert.Empty(directory.Blocked);
        Guid rae = directory.Members.Single().Id;
        directory = (await owner.Ok(RemoteCommand.SetMemberVerified, workspace.Id, request => request with { MemberId = rae, Enabled = true })).Accounts!;
        Assert.Equal([MemberAction.Verified, MemberAction.Unblocked, MemberAction.Blocked], directory.History.Select(entry => entry.Action));
        Assert.Equal(("Rae", true), (directory.History[0].Target.Name, directory.History[0].Actor.IsVerified));
    }

    [Fact]
    public async Task TheFilesOfAReportReachTheSessionThatWorksOnIt()
    {
        (WorkspaceInfo workspace, _) = await Project();
        TrackerClient owner = await Owner();
        UploadedFile file = new() { Name = "log.txt", Data = Convert.ToBase64String(Encoding.UTF8.GetBytes("trace")) };
        ChangeDetail change = (await owner.Ok(RemoteCommand.CreateChange, workspace.Id, request => request with { Name = "Crash", Text = "look at the log", Files = [file] })).Change!;

        await owner.Ok(RemoteCommand.SendPreparedPrompt, workspace.Id, request => request with { ChangeId = change.Summary.Id, PromptId = change.Prompts[0].Id, Revision = 0 });
        ChangeDetail ready = await Until(owner, workspace.Id, change.Summary.Id, found => found.Summary.Status == ChangeStatus.Ready && found.Work.Count >= 2);

        ChatHistory history = await Connection.GetHistory(ready.SessionId!.Value, null, null, null, CancellationToken.None);
        string sent = history.Messages.First(message => message.Role == MessageRole.User).Text;
        string path = sent.Split('\n').Single(line => line.StartsWith("Attached file: ", StringComparison.Ordinal))["Attached file: ".Length..];
        Assert.Contains(ready.SessionId.Value.ToString("N"), path);
        Assert.Equal("trace", await File.ReadAllTextAsync(path));

        // The next prompt goes to the session that is there.
        change = (await owner.Ok(RemoteCommand.AddPreparedPrompt, workspace.Id, request => request with { ChangeId = change.Summary.Id })).Change!;
        change = await Write(owner, workspace.Id, change, 0, "again");
        await owner.Ok(RemoteCommand.SetPromptFile, workspace.Id, request => request with { ChangeId = change.Summary.Id, PromptId = change.Prompts[0].Id, FileId = change.Files[0].Id, Enabled = true });
        change = (await owner.Ok(RemoteCommand.GetChange, workspace.Id, request => request with { ChangeId = change.Summary.Id })).Change!;
        await owner.Ok(RemoteCommand.SendPreparedPrompt, workspace.Id, request => request with { ChangeId = change.Summary.Id, PromptId = change.Prompts[0].Id, Revision = change.Prompts[0].Revision });
        await Until(owner, workspace.Id, change.Summary.Id, found => found.Work.Count >= 4);

        history = await Connection.GetHistory(ready.SessionId.Value, null, null, null, CancellationToken.None);
        Assert.Equal(2, history.Messages.Count(message => message.Role == MessageRole.User && message.Text.Contains("Attached file: ", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task AChangeStartedInTheFullInterfaceShowsInTheTracker()
    {
        (WorkspaceInfo workspace, _) = await Project();
        TrackerClient owner = await Owner();

        WorkspaceInfo started = await Connection.StartChange(workspace.Id, "add a greeting", CancellationToken.None);

        ChangeSummary listed = null!;
        await TestServer.Until(async () => (listed = (await owner.Ok(RemoteCommand.ListChanges, workspace.Id, request => request)).Board!.Changes.SingleOrDefault()!) is { Status: ChangeStatus.Ready });
        ChangeDetail detail = await Until(owner, workspace.Id, listed.Id, change => change.Work.Count >= 2);
        Assert.Equal(started.Id, detail.SessionId);
        Assert.Equal("Owner", listed.Reporter.Name);
        Assert.True(listed.Reporter.IsVerified);
    }

    [Fact]
    public async Task ReportersCommentUntilLockedAndAnAccountCanBeLetEditPrompts()
    {
        (WorkspaceInfo workspace, _) = await Project();
        TrackerClient owner = await Owner();
        await AllowAnonymous(owner, workspace.Id);
        TrackerClient visitor = await Visitor(workspace);
        (TrackerClient reporter, MemberInfo member) = await Member(owner, workspace, "Rae", GuestLevel.Reporter);
        await owner.Ok(RemoteCommand.SetMemberVerified, workspace.Id, request => request with { MemberId = member.Id, Enabled = true });
        ChangeDetail change = (await owner.Ok(RemoteCommand.CreateChange, workspace.Id, request => request with { Name = "Discuss", Text = "plan" })).Change!;
        Func<RemoteRequest, RemoteRequest> about = request => request with { ChangeId = change.Summary.Id };

        await reporter.Ok(RemoteCommand.CommentChange, workspace.Id, request => about(request) with { Text = "from an account" });
        await visitor.Ok(RemoteCommand.CommentChange, workspace.Id, request => about(request) with { Text = "from nobody known" });
        ChangeDetail seen = (await owner.Ok(RemoteCommand.GetChange, workspace.Id, about)).Change!;

        Assert.Equal([true, false], seen.Comments.Select(comment => comment.Author.IsVerified));
        ChangeCollaborator collaborator = Assert.Single(seen.Collaborators);
        Assert.Equal("Rae", collaborator.Person.Name);
        Assert.False((await reporter.Ok(RemoteCommand.GetChange, workspace.Id, about)).Change!.Prompts[0].CanEdit);
        await reporter.Refused(RemoteCommand.EditPreparedPrompt, workspace.Id, request => about(request) with { PromptId = seen.Prompts[0].Id, Revision = 0, Splice = new TextSplice { Start = 0, Length = 0, Text = "x" } }, "may not edit");

        await owner.Ok(RemoteCommand.SetPromptAccess, workspace.Id, request => about(request) with { CollaboratorId = collaborator.Id, Enabled = true });
        change = (await owner.Ok(RemoteCommand.AddPreparedPrompt, workspace.Id, about)).Change!;
        Assert.All((await reporter.Ok(RemoteCommand.GetChange, workspace.Id, about)).Change!.Prompts, prompt => Assert.True(prompt.CanEdit));

        await owner.Ok(RemoteCommand.SetPromptAccess, workspace.Id, request => about(request) with { PromptId = change.Prompts[0].Id, CollaboratorId = collaborator.Id, Enabled = false });
        Assert.Equal([false, true], (await reporter.Ok(RemoteCommand.GetChange, workspace.Id, about)).Change!.Prompts.Select(prompt => prompt.CanEdit));

        await owner.Ok(RemoteCommand.SetCommentsLocked, workspace.Id, request => about(request) with { Enabled = true });
        await visitor.Refused(RemoteCommand.CommentChange, workspace.Id, request => about(request) with { Text = "more" }, "locked");
        await owner.Ok(RemoteCommand.CommentChange, workspace.Id, request => about(request) with { Text = "the last word" });
    }

    [Fact]
    public async Task LevelsBoundWhatAccountsMayDoAndAccountsEndWithManagedTracking()
    {
        (WorkspaceInfo workspace, _) = await Project();
        TrackerClient owner = await Owner();
        (TrackerClient manager, _) = await Member(owner, workspace, "Lead", GuestLevel.Manager);
        (TrackerClient boss, MemberInfo admin) = await Member(owner, workspace, "Boss", GuestLevel.Admin);
        (TrackerClient plain, MemberInfo junior) = await Member(manager, workspace, "Junior", GuestLevel.Reporter);
        Assert.Equal(GuestLevel.Manager, manager.Identity!.Level);

        await manager.Refused(RemoteCommand.SetMemberLevel, workspace.Id, request => request with { MemberId = junior.Id, Level = GuestLevel.Manager, Force = true }, "below your own");
        await manager.Refused(RemoteCommand.DeleteMember, workspace.Id, request => request with { MemberId = admin.Id }, "below your own");
        await manager.Refused(RemoteCommand.SetAccountSettings, workspace.Id, request => request with { Accounts = new AccountSettings() }, "may not");
        await manager.Ok(RemoteCommand.SetMemberLevel, workspace.Id, request => request with { MemberId = junior.Id, Level = GuestLevel.Developer, Force = true });
        await plain.Closed();
        TrackerClient developer = await Join(new HandshakeRequest { AccessKey = string.Empty, Link = workspace.LinkName, Token = plain.Token });
        await developer.Refused(RemoteCommand.ListMembers, workspace.Id, request => request, "may not");
        await developer.Refused(RemoteCommand.ListGuestKeys, workspace.Id, request => request, "may not");

        await boss.Ok(RemoteCommand.SetAccountSettings, workspace.Id, request => request with { Accounts = new AccountSettings { Anonymous = AnonymousAccess.View } });
        WorkspaceSettings settings = (await boss.Ok(RemoteCommand.GetWorkspaceSettings, workspace.Id, request => request)).Settings!;
        Assert.Null(settings.GlobalCommitEmail);
        RemoteResponse saved = await boss.Ok(RemoteCommand.SetWorkspaceSettings, workspace.Id, request => request with { Settings = settings with { AutoMerge = AutoMergeMode.On, Tracking = TrackingMode.Full, IsSandboxed = !settings.IsSandboxed } });
        Assert.Equal(AutoMergeMode.On, saved.Settings!.AutoMerge);
        Assert.Equal(TrackingMode.Managed, saved.Settings.Tracking);
        Assert.Equal(settings.IsSandboxed, saved.Settings.IsSandboxed);

        TrackerClient visitor = await Visitor(workspace);
        await visitor.Ok(RemoteCommand.ListChanges, workspace.Id, request => request);
        await visitor.Refused(RemoteCommand.CreateChange, workspace.Id, request => request with { Name = "No", Text = "no" }, "Sign in");
        await Connection.SetTracking(workspace.Id, TrackingMode.Full, CancellationToken.None);
        await visitor.Closed();
        await developer.Closed();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Visitor(workspace, "Kim"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Join(new HandshakeRequest { AccessKey = string.Empty, Link = workspace.LinkName, Token = developer.Token }));
    }

    [Fact]
    public async Task ASignUpThatNeedsApprovalIsLetInOnceApprovedAndCanThenBeDeactivated()
    {
        (WorkspaceInfo workspace, _) = await Project();
        TrackerClient owner = await Owner();
        await owner.Ok(RemoteCommand.SetAccountSettings, workspace.Id, request => request with { Accounts = new AccountSettings { SignUp = true, ApproveSignUps = true } });
        HandshakeRequest signUp = new() { AccessKey = string.Empty, Link = workspace.LinkName, Name = "Sam", Email = "sam@example.com", Password = "password1" };

        InvalidOperationException waiting = await Assert.ThrowsAsync<InvalidOperationException>(() => Join(signUp));
        MemberInfo member = Assert.Single((await owner.Ok(RemoteCommand.ListMembers, workspace.Id, request => request)).Accounts!.Members);
        Assert.Equal((true, false, GuestLevel.Reporter), (member.IsPending, member.IsVerified, member.Level));

        await owner.Ok(RemoteCommand.ApproveMember, workspace.Id, request => request with { MemberId = member.Id, Enabled = true });
        TrackerClient sam = await Join(new HandshakeRequest { AccessKey = string.Empty, Link = workspace.LinkName, Token = (string)waiting.Data["token"]! });
        Assert.True(sam.Identity!.IsVerified);
        await sam.Ok(RemoteCommand.CreateChange, workspace.Id, request => request with { Name = "Mine", Text = "please" });
        await sam.Ok(RemoteCommand.UpdateProfile, workspace.Id, request => request with { Name = "Samuel", Email = "sam@example.com" });
        ChangeSummary listed = Assert.Single((await owner.Ok(RemoteCommand.ListChanges, workspace.Id, request => request)).Board!.Changes);
        Assert.Equal(("Samuel", false), (listed.Reporter.Name, listed.Reporter.IsVerified));

        await owner.Ok(RemoteCommand.SetMemberActive, workspace.Id, request => request with { MemberId = member.Id, Enabled = false });
        await sam.Closed();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Join(new HandshakeRequest { AccessKey = string.Empty, Link = workspace.LinkName, Email = "sam@example.com", Password = "password1" }));
    }
}
