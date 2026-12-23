namespace Markwardt.AutoRemote.Tests.Integration;

public sealed class IsolationManagedModeTests
{
    private readonly string? command = Environment.GetEnvironmentVariable("AUTO_REMOTE_INCUS");

    private async Task<WorkspaceInfo> Started(TestServer server, IServerConnection connection, Guid main, string request)
    {
        WorkspaceInfo change = await connection.StartChange(main, request, CancellationToken.None);
        await TestServer.Until(async () => (await server.Connection.ListWorkspaces(CancellationToken.None)).Sessions.FirstOrDefault(session => session.Id == change.Id) is { Side.State: SideSessionState.Ready });
        await TestServer.Until(async () => await server.Connection.GetWorkspaceState(change.Id, CancellationToken.None) == WorkspaceState.Ready && (await server.Connection.ListFiles(change.Id, string.Empty, false, CancellationToken.None)).Entries.Any(entry => entry.Name == "shared.txt"));
        return change;
    }

    private async Task Gone(TestServer server, Guid id)
        => await TestServer.Until(async () => (await server.Connection.ListWorkspaces(CancellationToken.None)).Sessions.All(session => session.Id != id), async () => (await server.Connection.ListWorkspaces(CancellationToken.None)).Sessions.FirstOrDefault(session => session.Id == id)?.Side?.Error ?? "still there");

    [IncusFact]
    public async Task AnIsolatedWorkspaceInManagedModeMergesChangesForTheOwnerAndGuests()
    {
        CancellationToken none = CancellationToken.None;
        string root = Path.Combine(Path.GetTempPath(), "autoremote-iso-" + Guid.NewGuid().ToString("N"));
        string folder = Path.Combine(root, "app");
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "seed.txt"), "seed\n");
        CommandRunner runner = new();
        string? instance = null;
        int conflicts = 0;
        TestServer server = await TestServer.Start(root, "server", incusCommand: command);
        server.Ai = (session, prompt) =>
        {
            string text = prompt.Text.Split("\n\n[Auto Remote]\n")[0];

            if (text.StartsWith("Write a title", StringComparison.Ordinal) || text.StartsWith("This session is making a change", StringComparison.Ordinal))
            {
                return [new PromptMessageEvent { Text = "Add the isolated feature" }];
            }

            if (text.StartsWith("Write a git commit message", StringComparison.Ordinal))
            {
                return [new PromptMessageEvent { Text = "Save the work" }];
            }

            if (text.StartsWith("This produced merge conflicts in: ", StringComparison.Ordinal))
            {
                conflicts++;
                File.WriteAllText(Path.Combine(session.WorkspacePath!, "shared.txt"), "both\n");
                return [new PromptMessageEvent { Text = "resolved" }];
            }

            string[] words = text.Split(' ', 3);

            if (words[0] == "write")
            {
                File.WriteAllText(Path.Combine(session.WorkspacePath!, words[1]), words[2] + "\n");
            }

            return [new PromptMessageEvent { Text = $"did: {words[0]}" }];
        };

        try
        {
            WorkspaceInfo workspace = await server.Connection.CreateWorkspace(folder, AiService.ClaudeCode, null, null, none);
            WorkspaceInfo isolated = await server.Connection.MakeIsolated(workspace.Id, none);
            instance = $"arm-{workspace.Id:N}"[..16];
            Assert.True(isolated.IsIsolated);

            WorkspaceInfo managed = await server.Connection.SetTracking(workspace.Id, TrackingMode.Managed, none);
            Assert.Equal(TrackingMode.Managed, managed.Tracking);
            Assert.True((await server.Connection.GetGitStatus(workspace.Id, none)).IsRepo);
            Assert.False(Directory.Exists(Path.Combine(folder, ".git")));

            WorkspaceInfo change = await server.Connection.StartChange(workspace.Id, "write feature.txt hello", none);
            await TestServer.Until(async () => (await server.Connection.ListWorkspaces(none)).Sessions.FirstOrDefault(session => session.Id == change.Id) is { Side.State: SideSessionState.Ready });
            await TestServer.Until(async () => await server.Connection.GetWorkspaceState(change.Id, none) == WorkspaceState.Ready && (await server.Connection.ReadFile(change.Id, "feature.txt", none)).Text == "hello\n");

            Assert.True((await server.Connection.ListFiles(workspace.Id, string.Empty, false, none)).Entries.All(entry => entry.Name != "feature.txt"));
            (int sessionCode, string sessionFiles) = await runner.Run(command!, ["exec", instance, "--", "ls", "-a", "/work"], none);
            Assert.Equal(0, sessionCode);
            Assert.Contains("app", sessionFiles, StringComparison.Ordinal);
            Assert.Contains(".sessions", sessionFiles, StringComparison.Ordinal);

            await server.Connection.SetChangeComplete(change.Id, true, none);
            await server.Connection.MergeChange(change.Id, none);
            await TestServer.Until(async () => (await server.Connection.ListWorkspaces(none)).Sessions.All(session => session.Id != change.Id), async () => (await server.Connection.ListWorkspaces(none)).Sessions.FirstOrDefault()?.Side?.Error ?? "still there");

            Assert.Equal("hello\n", (await server.Connection.ReadFile(workspace.Id, "feature.txt", none)).Text);
            GitHistory history = await server.Connection.GetGitHistory(workspace.Id, 0, null, none);
            Assert.Equal("Add the isolated feature", history.Commits[0].Subject);
            Assert.False((await server.Connection.GetGitStatus(workspace.Id, none)).HasChanges);
            (int code, string worktrees) = await runner.Run(command!, ["exec", instance, "--", "git", "-C", "/work/app", "worktree", "list"], none);
            Assert.Equal(0, code);
            Assert.Single(worktrees.Trim().Split('\n'));
            Assert.False(File.Exists(Path.Combine(folder, "feature.txt")));

            WorkspaceInfo linked = (await server.Connection.ListWorkspaces(none)).Workspaces.Single(entry => entry.Id == workspace.Id);
            using TrackerClient host = await TrackerClient.Connect(server.Port, new HandshakeRequest { AccessKey = "secret" });
            WorkspaceInfo mine;
            WorkspaceInfo theirs;
            string token;

            using (TrackerClient developer = (await TrackerClient.Member(server.Port, host, linked, "Ada", "ada@example.com", GuestLevel.Developer)).Client)
            {
                token = developer.Token!;
                mine = await Started(server, server.Connection, workspace.Id, "write shared.txt one");
                theirs = (await developer.Ok(RemoteCommand.StartChange, workspace.Id, request => request with { Text = "write shared.txt two" })).Workspace!;
                await TestServer.Until(async () => (await server.Connection.ListWorkspaces(none)).Sessions.FirstOrDefault(session => session.Id == theirs.Id) is { Side.State: SideSessionState.Ready });
                await TestServer.Until(async () => await server.Connection.GetWorkspaceState(theirs.Id, none) == WorkspaceState.Ready && (await server.Connection.ListFiles(theirs.Id, string.Empty, false, none)).Entries.Any(entry => entry.Name == "shared.txt"));
                Assert.Equal(2, (await developer.Ok(RemoteCommand.GetGitHistory, workspace.Id, request => request)).GitHistory!.Commits.Count);
                Assert.True((await developer.Ok(RemoteCommand.SetChangeComplete, theirs.Id, request => request with { Enabled = true })).Workspace!.Side!.IsComplete);
                await developer.Refused(RemoteCommand.SetTracking, workspace.Id, request => request with { Tracking = TrackingMode.Full }, "may not");
                await developer.Refused(RemoteCommand.ListMembers, workspace.Id, request => request, "may not");
                await developer.Refused(RemoteCommand.Prompt, workspace.Id, request => request with { Text = "write no.txt no" }, string.Empty);

                // Owner merges by itself only what the owner marks complete.
                WorkspaceSettings owners = await server.Connection.GetWorkspaceSettings(workspace.Id, none);
                await server.Connection.SetWorkspaceSettings(workspace.Id, owners with { AutoMerge = AutoMergeMode.Owner }, none);
                await developer.Ok(RemoteCommand.SetChangeComplete, theirs.Id, request => request with { Enabled = false });
                WorkspaceInfo marked = (await developer.Ok(RemoteCommand.SetChangeComplete, theirs.Id, request => request with { Enabled = true })).Workspace!;
                Assert.Equal((true, false), (marked.Side!.IsComplete, marked.Side.IsMerging));
            }

            WorkspaceSettings settings = await server.Connection.GetWorkspaceSettings(workspace.Id, none);
            await server.Connection.SetWorkspaceSettings(workspace.Id, settings with { AutoMerge = AutoMergeMode.Owner }, none);
            await server.Connection.SetChangeComplete(mine.Id, true, none);
            await Gone(server, mine.Id);

            using (TrackerClient returning = await TrackerClient.Connect(server.Port, new HandshakeRequest { AccessKey = string.Empty, Link = linked.LinkName, Token = token }))
            {
                await returning.Ok(RemoteCommand.MergeChange, theirs.Id, request => request);
                await Gone(server, theirs.Id);
            }

            Assert.Equal(1, conflicts);
            Assert.Equal("both\n", (await server.Connection.ReadFile(workspace.Id, "shared.txt", none)).Text);
            Assert.False((await server.Connection.GetGitStatus(workspace.Id, none)).HasChanges);
            Assert.Equal(4, (await server.Connection.GetGitHistory(workspace.Id, 0, null, none)).Commits.Count);
            (int branchCode, string branches) = await runner.Run(command!, ["exec", instance, "--", "git", "-C", "/work/app", "branch", "--format=%(refname:short)"], none);
            Assert.Equal(0, branchCode);
            Assert.Single(branches.Trim().Split('\n'));
            Assert.False(File.Exists(Path.Combine(folder, "shared.txt")));
        }
        finally
        {
            await server.DisposeAsync();

            if (instance is not null)
            {
                await runner.Run(command!, ["delete", instance, "--force"], none);
            }

            Directory.Delete(root, true);
        }
    }
}
