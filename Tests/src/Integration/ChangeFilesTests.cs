namespace Markwardt.AutoRemote.Tests.Integration;

public sealed class ChangeFilesTests : IAsyncLifetime
{
    private readonly TempFolder temp = new();

    private readonly Mock<IWorkspaceManager> workspaces = new();

    private readonly Guid workspace = Guid.NewGuid();

    private readonly BoardActor owner = new(GuestLevel.Admin, "Owner");

    private readonly ChangeBoard board;

    public ChangeFilesTests()
    {
        workspaces.Setup(x => x.Get(workspace, It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceInfo { Id = workspace, Folder = "/work/app", Tracking = TrackingMode.Managed });
        workspaces.Setup(x => x.Sides(workspace)).Returns([]);
        board = new ChangeBoard(workspaces.Object, Mock.Of<IPromptService>(), Mock.Of<ISavedInputs>(), Mock.Of<IWorkspaceActivity>(), Mock.Of<IAgendaService>(), Mock.Of<IAccounts>(), Mock.Of<IEventHub>(), TimeProvider.System, Mock.Of<IWorkspaceLoops>());
    }

    public Task InitializeAsync() => board.Open(temp.Path, CancellationToken.None);

    public async Task DisposeAsync()
    {
        await board.Flush();
        temp.Dispose();
    }

    private UploadedFile Upload(string name, string content) => new() { Name = name, Data = Convert.ToBase64String(Encoding.UTF8.GetBytes(content)) };

    private Task<ChangeDetail> Read(Guid change) => board.Read(workspace, change, owner, CancellationToken.None);

    private async Task<string> Content(Guid change, Guid file) => Encoding.UTF8.GetString(Convert.FromBase64String((await board.ReadFile(workspace, change, file, CancellationToken.None)).Data));

    [Fact]
    public async Task TheFilesOfAReportGoWithItsFirstPrompt()
    {
        Guid change = await board.Create(workspace, "title", "text", [Upload("../../shot.png", "picture")], owner, CancellationToken.None);

        ChangeDetail detail = await Read(change);
        TrackerFile file = Assert.Single(detail.Files);
        Assert.Equal(("shot.png", 7L), (file.Name, file.Size));
        Assert.Equal([file.Id], detail.Prompts[0].Files);
        Assert.Equal("picture", await Content(change, file.Id));

        PreparedSend send = await board.Take(workspace, change, detail.Prompts[0].Id, 0, CancellationToken.None);

        PromptFile sent = Assert.Single(send.Files);
        Assert.Equal(("shot.png", "picture"), (sent.Name, await File.ReadAllTextAsync(sent.Path)));
    }

    [Fact]
    public async Task ACommentsFilesAreChosenForAPromptAndGoWithTheComment()
    {
        Guid change = await board.Create(workspace, "title", "text", [], owner, CancellationToken.None);
        await board.Comment(workspace, change, "", [Upload("log.txt", "trace")], owner, CancellationToken.None);
        ChangeDetail detail = await Read(change);
        ChangeComment comment = Assert.Single(detail.Comments);
        Guid file = Assert.Single(comment.Files).Id;

        await board.SetPromptFile(workspace, change, detail.Prompts[0].Id, file, true, owner, CancellationToken.None);
        Assert.Equal([file], (await Read(change)).Prompts[0].Files);
        await board.SetPromptFile(workspace, change, detail.Prompts[0].Id, file, false, owner, CancellationToken.None);
        Assert.Empty((await Read(change)).Prompts[0].Files);
        await board.SetPromptFile(workspace, change, detail.Prompts[0].Id, file, true, owner, CancellationToken.None);

        await board.DeleteComment(workspace, change, comment.Id, CancellationToken.None);

        Assert.Empty((await Read(change)).Prompts[0].Files);
        await Assert.ThrowsAsync<RequestException>(() => board.ReadFile(workspace, change, file, CancellationToken.None));
        Assert.DoesNotContain(Directory.GetFiles(temp.Combine("changes"), "*", SearchOption.AllDirectories), path => path.Contains($"{file:N}"));
    }

    [Fact]
    public async Task RemovingAChangeRemovesItsFiles()
    {
        Guid change = await board.Create(workspace, "title", "text", [Upload("a.txt", "a")], owner, CancellationToken.None);
        string folder = temp.Combine(Path.Combine("changes", "files", $"{change:N}"));
        Assert.True(Directory.Exists(folder));

        await board.Remove(workspace, change);

        Assert.False(Directory.Exists(folder));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not base64!")]
    public async Task AnUnusableFileIsRefused(string data)
        => await Assert.ThrowsAsync<RequestException>(() => board.Create(workspace, "title", "text", [new UploadedFile { Name = "a", Data = data }], owner, CancellationToken.None));

    [Fact]
    public async Task APostCarriesABoundedAmount()
    {
        UploadedFile large = new() { Name = "a.bin", Data = Convert.ToBase64String(new byte[11 * 1024 * 1024]) };

        await Assert.ThrowsAsync<RequestException>(() => board.Create(workspace, "title", "text", [large, large], owner, CancellationToken.None));
        await Assert.ThrowsAsync<RequestException>(() => board.Create(workspace, "title", "text", [.. Enumerable.Repeat(Upload("a", "a"), 11)], owner, CancellationToken.None));
    }
}
