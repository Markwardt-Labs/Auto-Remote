namespace Markwardt.AutoRemote.Tests.Integration;

public sealed class IsolationSimpleModeTests
{
    private readonly string? command = Environment.GetEnvironmentVariable("AUTO_REMOTE_INCUS");

    private async Task<IServerConnection> Guest(SwarmTestServer server, string secret)
        => await new IServerConnection.Factory(new IMessageChannel.Factory(), Mock.Of<ILog>()).Connect(new ConnectionSettings { Host = "127.0.0.1", Port = server.Port, AccessKey = string.Empty, GuestKey = secret }, CancellationToken.None);

    private async Task<WorkspaceInfo> Started(SwarmTestServer server, IServerConnection connection, Guid main, string request)
    {
        WorkspaceInfo change = await connection.StartChange(main, request, CancellationToken.None);
        await SwarmTestServer.Until(async () => (await server.Connection.ListWorkspaces(CancellationToken.None)).Sessions.FirstOrDefault(session => session.Id == change.Id) is { Side.State: SideSessionState.Ready });
        await SwarmTestServer.Until(async () => await server.Connection.GetWorkspaceState(change.Id, CancellationToken.None) == WorkspaceState.Ready && (await server.Connection.ListFiles(change.Id, string.Empty, false, CancellationToken.None)).Entries.Any(entry => entry.Name == "shared.txt"));
        return change;
    }

    private async Task Gone(SwarmTestServer server, Guid id)
        => await SwarmTestServer.Until(async () => (await server.Connection.ListWorkspaces(CancellationToken.None)).Sessions.All(session => session.Id != id), async () => (await server.Connection.ListWorkspaces(CancellationToken.None)).Sessions.FirstOrDefault(session => session.Id == id)?.Side?.Error ?? "still there");

    [IncusFact]
    public async Task AnIsolatedWorkspaceInSimpleModeMergesChangesForTheOwnerAndGuests()
    {
        CancellationToken none = CancellationToken.None;
        string root = Path.Combine(Path.GetTempPath(), "autoremote-iso-" + Guid.NewGuid().ToString("N"));
        string folder = Path.Combine(root, "app");
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "seed.txt"), "seed\n");
        CommandRunner runner = new();
        string? instance = null;
        int conflicts = 0;
        SwarmTestServer server = await SwarmTestServer.Start(root, "server", incusCommand: command);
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

            WorkspaceInfo simple = await server.Connection.SetTracking(workspace.Id, TrackingMode.Simple, none);
            Assert.Equal(TrackingMode.Simple, simple.Tracking);
            Assert.True((await server.Connection.GetGitStatus(workspace.Id, none)).IsRepo);
            Assert.False(Directory.Exists(Path.Combine(folder, ".git")));

            WorkspaceInfo change = await server.Connection.StartChange(workspace.Id, "write feature.txt hello", none);
            await SwarmTestServer.Until(async () => (await server.Connection.ListWorkspaces(none)).Sessions.FirstOrDefault(session => session.Id == change.Id) is { Side.State: SideSessionState.Ready });
            await SwarmTestServer.Until(async () => await server.Connection.GetWorkspaceState(change.Id, none) == WorkspaceState.Ready && (await server.Connection.ReadFile(change.Id, "feature.txt", none)).Text == "hello\n");

            Assert.True((await server.Connection.ListFiles(workspace.Id, string.Empty, false, none)).Entries.All(entry => entry.Name != "feature.txt"));
            (int sessionCode, string sessionFiles) = await runner.Run(command!, ["exec", instance, "--", "ls", "-a", "/work"], none);
            Assert.Equal(0, sessionCode);
            Assert.Contains("app", sessionFiles, StringComparison.Ordinal);
            Assert.Contains(".sessions", sessionFiles, StringComparison.Ordinal);

            await server.Connection.SetChangeComplete(change.Id, true, none);
            await server.Connection.MergeChange(change.Id, none);
            await SwarmTestServer.Until(async () => (await server.Connection.ListWorkspaces(none)).Sessions.All(session => session.Id != change.Id), async () => (await server.Connection.ListWorkspaces(none)).Sessions.FirstOrDefault()?.Side?.Error ?? "still there");

            Assert.Equal("hello\n", (await server.Connection.ReadFile(workspace.Id, "feature.txt", none)).Text);
            GitHistory history = await server.Connection.GetGitHistory(workspace.Id, 0, null, none);
            Assert.Equal("Add the isolated feature", history.Commits[0].Subject);
            Assert.False((await server.Connection.GetGitStatus(workspace.Id, none)).HasChanges);
            (int code, string worktrees) = await runner.Run(command!, ["exec", instance, "--", "git", "-C", "/work/app", "worktree", "list"], none);
            Assert.Equal(0, code);
            Assert.Single(worktrees.Trim().Split('\n'));
            Assert.False(File.Exists(Path.Combine(folder, "feature.txt")));

            (string secret, IReadOnlyList<GuestKeyInfo> keys) = await server.Connection.CreateGuestKey(workspace.Id, "Ada", "ada@example.com", null, null, true, none);
            WorkspaceInfo mine;
            WorkspaceInfo theirs;

            await using (IServerConnection guest = await Guest(server, secret))
            {
                mine = await Started(server, server.Connection, workspace.Id, "write shared.txt one");
                theirs = await Started(server, guest, workspace.Id, "write shared.txt two");
                Assert.True((await guest.ListWorkspaces(none)).IsMergeDenied);
                Assert.Equal(2, (await guest.GetGitHistory(workspace.Id, 0, null, none)).Commits.Count);
                Assert.True((await guest.SetChangeComplete(theirs.Id, true, none)).Side!.IsComplete);
                await Assert.ThrowsAsync<RemoteException>(() => guest.MergeChange(theirs.Id, none));
                await Assert.ThrowsAsync<RemoteException>(() => guest.SetTracking(workspace.Id, TrackingMode.Full, none));
                await Assert.ThrowsAsync<RemoteException>(() => guest.SetGuestKeyMerge(workspace.Id, keys[0].Id, true, none));
                await Assert.ThrowsAsync<RemoteException>(() => guest.Prompt(workspace.Id, "write no.txt no", none));

                // Owner merges by itself only what the owner marks complete.
                WorkspaceSettings owners = await server.Connection.GetWorkspaceSettings(workspace.Id, none);
                await server.Connection.SetWorkspaceSettings(workspace.Id, owners with { AutoMerge = AutoMergeMode.Owner }, none);
                await guest.SetChangeComplete(theirs.Id, false, none);
                WorkspaceInfo marked = await guest.SetChangeComplete(theirs.Id, true, none);
                Assert.Equal((true, false), (marked.Side!.IsComplete, marked.Side.IsMerging));
            }

            WorkspaceSettings settings = await server.Connection.GetWorkspaceSettings(workspace.Id, none);
            await server.Connection.SetWorkspaceSettings(workspace.Id, settings with { AutoMerge = AutoMergeMode.Owner }, none);
            await server.Connection.SetChangeComplete(mine.Id, true, none);
            await Gone(server, mine.Id);
            Assert.True((await server.Connection.SetGuestKeyMerge(workspace.Id, keys[0].Id, true, none)).Single().CanMerge);

            await using (IServerConnection trusted = await Guest(server, secret))
            {
                Assert.False((await trusted.ListWorkspaces(none)).IsMergeDenied);
                await trusted.MergeChange(theirs.Id, none);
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
