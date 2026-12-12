namespace Markwardt.AutoRemote.Tests.Integration;

[Collection("Git")]
public sealed class GuestFullModeEndToEndTests : IAsyncLifetime
{
    private readonly TempFolder temp = new();

    private readonly GitService git = new();

    private SwarmTestServer server = null!;

    public async Task InitializeAsync()
    {
        server = await SwarmTestServer.Start(temp.Path, "server", guestsNeedNoMachine: true);
        server.Ai = (session, prompt) =>
        {
            string[] words = prompt.Text.Split("\n\n[Auto Remote]\n")[0].Split(' ', 3);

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

    private async Task<(WorkspaceInfo Workspace, string Folder)> Project(string name)
    {
        string folder = temp.Combine(name);
        Directory.CreateDirectory(folder);
        await Git(folder, "init", "--quiet", "--initial-branch=main");
        await Git(folder, "config", "user.name", "Owner");
        await Git(folder, "config", "user.email", "owner@example.com");
        await File.WriteAllTextAsync(Path.Combine(folder, "a.txt"), "one\n");
        await Git(folder, "add", "-A");
        await Git(folder, "commit", "--quiet", "-m", "first");
        return (await server.Connection.CreateWorkspace(folder, AiService.Local, null, null, CancellationToken.None), folder);
    }

    [Fact]
    public async Task AGuestDrivesGitSessionsAndLoopsOfItsWorkspaceAndNothingElse()
    {
        CancellationToken none = CancellationToken.None;
        (WorkspaceInfo workspace, string folder) = await Project("shared");
        (WorkspaceInfo other, _) = await Project("private");
        (string secret, _) = await server.Connection.CreateGuestKey(workspace.Id, "Ada", null, null, true, none);
        await using IServerConnection guest = await new IServerConnection.Factory(new IMessageChannel.Factory(), Mock.Of<ILog>()).Connect(new ConnectionSettings { Host = "127.0.0.1", Port = server.Port, AccessKey = string.Empty, GuestKey = secret }, none);
        int listChanges = 0;
        guest.EventReceived += heard =>
        {
            if (heard.Kind == RemoteEventKind.WorkspacesChanged)
            {
                Interlocked.Increment(ref listChanges);
            }
        };

        await File.WriteAllTextAsync(Path.Combine(folder, "b.txt"), "two\n");
        await guest.GitCommit(workspace.Id, "Guest commit", none);
        Assert.Equal("Guest commit", (await guest.GetGitHistory(workspace.Id, 0, null, none)).Commits[0].Subject);
        await guest.GitCreateBranch(workspace.Id, "feature", none);
        await guest.GitCheckout(workspace.Id, "main", false, none);
        await guest.GitDeleteBranch(workspace.Id, "feature", none);

        WorkspaceInfo side = await guest.CreateSideSession(workspace.Id, "fix", SideSessionStart.Commit, null, false, none);
        await SwarmTestServer.Until(async () => (await guest.ListWorkspaces(none)).Sessions.FirstOrDefault(session => session.Id == side.Id) is { Side.State: SideSessionState.Ready });
        await SwarmTestServer.Until(() => Task.FromResult(listChanges > 0));
        await guest.Prompt(side.Id, "write side.txt here", none);
        await SwarmTestServer.Until(async () => (await guest.GetSessionChanges(side.Id, none)).Any(change => change.Path == "side.txt"));
        await SwarmTestServer.Until(async () => await guest.GetWorkspaceState(side.Id, none) == WorkspaceState.Ready);
        await guest.DeleteSideSession(side.Id, none);
        await SwarmTestServer.Until(async () => (await guest.ListWorkspaces(none)).Sessions.Count == 0);

        await guest.StartLoop(workspace.Id, new LoopSettings { Prompt = "again", IntervalSeconds = 3600 }, none);
        Assert.NotNull(await guest.GetLoop(workspace.Id, none));
        await guest.CancelLoop(workspace.Id, null, none);

        await Assert.ThrowsAsync<RemoteException>(() => guest.GetWorkspaceSettings(workspace.Id, none));
        await Assert.ThrowsAsync<RemoteException>(() => guest.SetTracking(workspace.Id, TrackingMode.None, none));
        await Assert.ThrowsAsync<RemoteException>(() => guest.GetGitHistory(other.Id, 0, null, none));
        await Assert.ThrowsAsync<RemoteException>(() => guest.CreateSideSession(other.Id, "no", SideSessionStart.Commit, null, false, none));
        Assert.Equal(workspace.Id, Assert.Single((await guest.ListWorkspaces(none)).Workspaces).Id);
    }

    [Fact]
    public async Task AGitIdentityAGuestEntersStaysInTheRepository()
    {
        CancellationToken none = CancellationToken.None;
        (WorkspaceInfo workspace, string folder) = await Project("shared");
        (string secret, _) = await server.Connection.CreateGuestKey(workspace.Id, "Ada", null, null, true, none);
        await using IServerConnection guest = await new IServerConnection.Factory(new IMessageChannel.Factory(), Mock.Of<ILog>()).Connect(new ConnectionSettings { Host = "127.0.0.1", Port = server.Port, AccessKey = string.Empty, GuestKey = secret }, none);
        GitOutput before = await git.Run(folder, ["config", "--global", "user.name"], none);

        await guest.GitSetIdentity(workspace.Id, "Ada", "ada@example.com", none);

        Assert.Equal("Ada", await Git(folder, "config", "--local", "user.name"));
        Assert.Equal(before.Output, (await git.Run(folder, ["config", "--global", "user.name"], none)).Output);
    }
}
