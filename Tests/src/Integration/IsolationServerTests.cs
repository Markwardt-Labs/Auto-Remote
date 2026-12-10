namespace Markwardt.AutoRemote.Tests.Integration;

public sealed class IsolationServerTests
{
    private readonly string? command = Environment.GetEnvironmentVariable("AUTO_REMOTE_INCUS");

    [Fact]
    public async Task MakeIsolated_TellsTheUserWhenIncusIsNotThere()
    {
        string root = Path.Combine(Path.GetTempPath(), "autoremote-iso-" + Guid.NewGuid().ToString("N"));
        string folder = Path.Combine(root, "app");
        Directory.CreateDirectory(folder);

        try
        {
            await using SwarmTestServer server = await SwarmTestServer.Start(root, "server", incusCommand: "/nonexistent/incus");
            IsolationStatus status = await server.Connection.GetIsolation(null, CancellationToken.None);
            WorkspaceInfo workspace = await server.Connection.CreateWorkspace(folder, AiService.Local, null, null, CancellationToken.None);

            Assert.False(status.Available);
            Assert.False(string.IsNullOrWhiteSpace(status.Notice));
            RemoteException made = await Assert.ThrowsAsync<RemoteException>(() => server.Connection.MakeIsolated(workspace.Id, CancellationToken.None));
            RemoteException created = await Assert.ThrowsAsync<RemoteException>(() => server.Connection.CloneIsolatedWorkspace("https://example.invalid/x.git", root, null, AiService.Local, null, null, CancellationToken.None));
            Assert.Equal(status.Notice, made.Message);
            Assert.Equal(status.Notice, created.Message);
            Assert.False(Directory.Exists(Path.Combine(root, "x")));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [IncusFact]
    public async Task AnIsolatedWorkspace_SurvivesARestartTakesSnapshotsAndIsRemovedWithItsMachine()
    {
        CancellationToken none = CancellationToken.None;
        string root = Path.Combine(Path.GetTempPath(), "autoremote-iso-" + Guid.NewGuid().ToString("N"));
        string folder = Path.Combine(root, "app");
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "seed.txt"), "seed");
        CommandRunner runner = new();
        string? instance = null;
        SwarmTestServer server = await SwarmTestServer.Start(root, "server", incusCommand: command);

        try
        {
            WorkspaceInfo workspace = await server.Connection.CreateWorkspace(folder, AiService.ClaudeCode, null, null, none);
            Assert.True((await server.Connection.GetIsolation(null, none)).Available);

            WorkspaceInfo isolated = await server.Connection.MakeIsolated(workspace.Id, none);
            instance = $"arm-{workspace.Id:N}"[..16];

            Assert.True(isolated.IsIsolated);
            Assert.NotEqual(folder, isolated.Folder);
            Assert.Contains(isolated.Folder, (await server.Connection.ListWorkspaces(none)).Workspaces.Single().Folder, StringComparison.Ordinal);
            Assert.Equal("seed", (await server.Connection.ReadFile(workspace.Id, "seed.txt", none)).Text);

            await server.Connection.Prompt(workspace.Id, "hello", none);
            await SwarmTestServer.Until(() => System.Threading.Tasks.Task.FromResult(server.Asked.Any(item => item.Text.Contains("hello", StringComparison.Ordinal))));
            Assert.Equal(isolated.Folder, server.Asked.Last().Folder);

            await Assert.ThrowsAsync<RemoteException>(() => server.Connection.RenameWorkspace(workspace.Id, "other", none));
            await Assert.ThrowsAsync<RemoteException>(() => server.Connection.CreateSideSession(workspace.Id, "side", SideSessionStart.Files, null, false, none));

            IsolationStatus snapshots = await server.Connection.CreateSnapshot(workspace.Id, "clean", none);
            Assert.Equal(["clean", "initial"], snapshots.Snapshots.Order());
            await server.Connection.SetGitCredential(workspace.Id, "example.com", "ada", "tok3n", none);
            (int code, string credentials) = await runner.Run(command!, ["exec", instance, "--", "cat", "/root/.git-credentials"], none);
            Assert.Equal(0, code);
            Assert.Contains("ada:tok3n@example.com", credentials, StringComparison.Ordinal);
            Assert.False(File.Exists(Path.Combine(folder, ".git-credentials")));

            await server.Restart("server");
            await SwarmTestServer.Until(async () =>
            {
                try
                {
                    return (await server.Connection.ReadFile(workspace.Id, "seed.txt", none)).Text == "seed";
                }
                catch (RemoteException)
                {
                    return false;
                }
            });
            WorkspaceInfo again = Assert.Single((await server.Connection.ListWorkspaces(none)).Workspaces);
            Assert.True(again.IsIsolated);

            await server.Connection.ResetToSnapshot(workspace.Id, "clean", none);
            Assert.Contains("clean", (await server.Connection.GetIsolation(workspace.Id, none)).Snapshots);
            Assert.Equal("seed", (await server.Connection.ReadFile(workspace.Id, "seed.txt", none)).Text);
            Assert.Equal(["initial"], (await server.Connection.DeleteSnapshot(workspace.Id, "clean", none)).Snapshots);

            await server.Connection.DeleteWorkspace(workspace.Id, true, none);
            (_, string listed) = await runner.Run(command!, ["list", "-c", "n", "-f", "csv"], none);
            Assert.DoesNotContain(instance, listed, StringComparison.Ordinal);
            Assert.Equal("seed", await File.ReadAllTextAsync(Path.Combine(folder, "seed.txt")));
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

    [IncusFact]
    public async Task CloneWorkspace_WithIsolatedClonesInsideTheMachineAndNotOntoTheHost()
    {
        CancellationToken none = CancellationToken.None;
        string root = Path.Combine(Path.GetTempPath(), "autoremote-iso-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        CommandRunner runner = new();
        Guid? id = null;
        SwarmTestServer server = await SwarmTestServer.Start(root, "server", incusCommand: command);

        try
        {
            WorkspaceInfo cloned = await server.Connection.CloneIsolatedWorkspace("https://github.com/octocat/Hello-World.git", root, null, AiService.ClaudeCode, null, null, none);
            id = cloned.Id;

            Assert.True(cloned.IsIsolated);
            Assert.True((await server.Connection.GetGitStatus(cloned.Id, none)).IsRepo);
            Assert.Contains(await server.Connection.ListFiles(cloned.Id, string.Empty, false, none).ContinueWith(task => task.Result.Entries.Select(entry => entry.Name)), name => name == "README");
            Assert.False(Directory.Exists(Path.Combine(root, "Hello-World", ".git")));
            Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(root, "Hello-World")));
        }
        finally
        {
            await server.DisposeAsync();

            if (id is { } known)
            {
                await runner.Run(command!, ["delete", $"arm-{known:N}"[..16], "--force"], none);
            }

            Directory.Delete(root, true);
        }
    }
}
