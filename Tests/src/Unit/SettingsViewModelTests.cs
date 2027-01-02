namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class SettingsViewModelTests
{
    private readonly Mock<IServerConnection> connection = new();

    private readonly WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app", Service = AiService.Codex };

    private readonly List<WorkspaceSettings> saved = [];

    private WorkspaceSettings Current => new()
    {
        Service = AiService.Codex,
        Model = "terra",
        Effort = "high",
        IsSandboxed = true,
        IsWebAllowed = true,
        Instructions = "work in the foreground",
        Descriptors = new Dictionary<string, string> { ["Provider"] = "Codex", ["Model"] = "GPT 5.6" }
    };

    private async Task Until(Func<bool> condition)
    {
        for (int attempt = 0; attempt < 500 && !condition(); attempt++)
        {
            await Task.Delay(20);
        }

        Assert.True(condition());
    }

    private void Session(WorkspaceSettings settings) => connection.Setup(x => x.GetWorkspaceSettings(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(settings);

    private void Accept() => connection.Setup(x => x.SetWorkspaceSettings(workspace.Id, It.IsAny<WorkspaceSettings>(), It.IsAny<CancellationToken>())).ReturnsAsync((Guid _, WorkspaceSettings given, CancellationToken _) =>
    {
        saved.Add(given);
        return given;
    });

    private SettingsViewModel Settings()
    {
        Listed();
        return new(connection.Object, workspace);
    }

    private void Listed() => connection.Setup(x => x.ListModels(null, workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new TestModels().Of(AiService.Codex));

    [Fact]
    public async Task Opening_ShowsTheProviderOfTheWorkspaceAndTheSettingsOfItsAiSession()
    {
        Session(Current);

        SettingsViewModel settings = Settings();
        await Until(() => settings.Instructions.Length > 0);

        Assert.Equal("OpenAI Codex", settings.ProviderName);
        Assert.Equal(("Terra", "High", false), (settings.Run.SelectedModel!.Name, settings.Run.SelectedEffort!.Name, settings.Run.ShowVersion));
        Assert.Equal((true, true, false), (settings.IsSandboxed, settings.IsWebAllowed, settings.IsImageGenerationAllowed));
        Assert.Equal("work in the foreground", settings.Instructions);
        Assert.False(settings.HasPending);
        Assert.Equal(["Provider", "Model"], settings.Details.Select(line => line.Name));
        Assert.True(settings.HasDetails);
    }

    [Fact]
    public async Task Choices_ListTheModelsOfTheProviderAndTheEffortsOfTheChosenOne()
    {
        Session(Current);

        SettingsViewModel settings = Settings();
        await Until(() => settings.HasDetails);

        Assert.Equal(["Sol", "Terra", "Luna"], settings.Run.Models.Select(choice => choice.Name));
        Assert.Equal(["Low", "Medium", "High", "Extra High", "Max"], settings.Run.Efforts.Select(choice => choice.Name));
    }

    [Fact]
    public async Task Reloading_ReadsTheSettingsAgainSoAChangeFromAnotherClientShows()
    {
        Session(Current);
        SettingsViewModel settings = Settings();
        await Until(() => settings.Run.SelectedEffort?.Value == "high");
        Session(Current with { Effort = "low", Model = "sol" });

        await settings.Reload();

        Assert.Equal(("sol", "low"), (settings.Run.SelectedModel!.Value, settings.Run.SelectedEffort!.Value));
    }

    [Fact]
    public async Task Edits_ArePendingAndNothingIsSentUntilTheyAreApplied()
    {
        Session(Current);
        Accept();
        SettingsViewModel settings = Settings();
        await Until(() => settings.HasDetails);

        settings.Run.SelectedModel = settings.Run.Models.Single(choice => choice.Value == "sol");
        settings.Run.SelectedEffort = settings.Run.Efforts.Single(choice => choice.Value == "max");
        settings.IsSandboxed = false;
        settings.IsWebAllowed = false;
        settings.IsImageGenerationAllowed = true;
        settings.Instructions = "be brief";

        Assert.True(settings.HasPending);
        Assert.Empty(saved);
        Assert.Equal(("sol", "max", false, false, true, "be brief"), (settings.Run.SelectedModel!.Value, settings.Run.SelectedEffort!.Value, settings.IsSandboxed, settings.IsWebAllowed, settings.IsImageGenerationAllowed, settings.Instructions));
    }

    [Fact]
    public async Task Apply_SendsEveryEditTogetherOnceAndClearsWhatWasPending()
    {
        Session(Current);
        Accept();
        SettingsViewModel settings = Settings();
        await Until(() => settings.HasDetails);
        settings.Run.SelectedModel = settings.Run.Models.Single(choice => choice.Value == "sol");
        settings.IsSandboxed = false;
        settings.Instructions = "  be brief  ";

        bool applied = await settings.Apply();

        Assert.True(applied);
        WorkspaceSettings sent = Assert.Single(saved);
        Assert.Equal(("sol", "high", false, true, "be brief"), (sent.Model, sent.Effort, sent.IsSandboxed, sent.IsWebAllowed, sent.Instructions));
        Assert.False(settings.HasPending);
        Assert.Equal("be brief", settings.Instructions);
    }

    private readonly SavedPrompt globalReview = new() { Id = Guid.NewGuid(), Name = "Review", Prompt = "global review" };

    private readonly SavedPrompt globalShip = new() { Id = Guid.NewGuid(), Name = "Ship", Prompt = "ship\nit" };

    private readonly SavedPrompt own = new() { Id = Guid.NewGuid(), Name = "Mine", Prompt = "my prompt" };

    private async Task<SettingsViewModel> WithPrompts()
    {
        Session(Current with { Instructions = "x", SavedPrompts = [own], DisabledPrompts = [globalShip.Id], GlobalSavedPrompts = [globalReview, globalShip] });
        Accept();
        SettingsViewModel settings = Settings();
        await Until(() => settings.Instructions.Length > 0);
        return settings;
    }

    [Fact]
    public async Task SavedPrompts_ShowTheOnesOfTheWorkspaceAndEveryGlobalOneOnUnlessTurnedOff()
    {
        SettingsViewModel settings = await WithPrompts();

        Assert.Equal([("Mine", "my prompt")], settings.SavedPrompts.Rows.Select(row => (row.Name, row.Prompt)));
        Assert.Equal([("Review", "global review", true), ("Ship", "ship it", false)], settings.GlobalPrompts.Select(row => (row.Name, row.Preview, row.IsOn)));
        Assert.True(settings.HasGlobalPrompts);
        Assert.False(settings.HasPending);
    }

    [Fact]
    public async Task SavedPrompts_TurningAGlobalOneOffOrOnIsSentWhenTheSettingsClose()
    {
        SettingsViewModel settings = await WithPrompts();
        InheritedPromptViewModel review = settings.GlobalPrompts[0];

        review.IsOn = false;
        Assert.True(settings.HasPending);
        review.IsOn = true;
        Assert.False(settings.HasPending);

        review.IsOn = false;
        settings.GlobalPrompts[1].IsOn = true;
        Assert.True(await settings.Apply());

        Assert.Equal([globalReview.Id], saved.Single().DisabledPrompts);
        Assert.Equal([own], saved.Single().SavedPrompts);
        Assert.Equal([false, true], settings.GlobalPrompts.Select(row => row.IsOn));
        Assert.False(settings.HasPending);
    }

    [Fact]
    public async Task SavedPrompts_OfTheWorkspaceCanBeAddedEditedAndDeletedAndAreSentWhenTheSettingsClose()
    {
        SettingsViewModel settings = await WithPrompts();
        SavedPromptListViewModel list = settings.SavedPrompts;

        // A row nothing was typed in is nothing to send.
        list.AddCommand.Execute(null);
        Assert.Equal((2, true, "New Prompt", false), (list.Rows.Count, list.Rows[1].IsExpanded, list.Rows[1].Title, settings.HasPending));

        list.Rows[1].Name = "  Docs ";
        list.Rows[1].Prompt = " write the docs ";
        list.Rows[0].Prompt = "my better prompt";
        Assert.True(settings.HasPending);
        Assert.True(await settings.Apply());

        Assert.Equal([own with { Prompt = "my better prompt" }, new SavedPrompt { Id = Guid.Empty, Name = "Docs", Prompt = "write the docs" }], saved.Single().SavedPrompts);

        list.Rows[0].AskDeleteCommand.Execute(null);
        Assert.Equal((true, 2, false), (list.Rows[0].IsConfirmingDelete, list.Rows.Count, settings.HasPending));
        list.Rows[0].CancelDeleteCommand.Execute(null);
        Assert.False(list.Rows[0].IsConfirmingDelete);
        list.Rows[0].AskDeleteCommand.Execute(null);
        list.Rows[0].DeleteCommand.Execute(null);

        Assert.True(settings.HasPending);
        Assert.True(await settings.Apply());
        Assert.Equal(["Docs"], saved[^1].SavedPrompts.Select(prompt => prompt.Name));
    }

    [Fact]
    public async Task SavedPrompts_ABlankRowIsDeletedAtOnceAndStaysWhileTheSettingsAreReadAgain()
    {
        SettingsViewModel settings = await WithPrompts();
        SavedPromptListViewModel list = settings.SavedPrompts;
        list.Rows[0].IsExpanded = true;
        list.AddCommand.Execute(null);

        await settings.Reload();

        Assert.Equal((2, true), (list.Rows.Count, list.Rows[0].IsExpanded));

        list.Rows[1].AskDeleteCommand.Execute(null);

        Assert.Equal((1, false), (list.Rows.Count, settings.HasPending));
    }

    [Fact]
    public async Task SavedPrompts_CannotBeAddedBeforeTheSettingsWereReadSinceThatWouldReplaceThem()
    {
        TaskCompletionSource<WorkspaceSettings> slow = new();
        connection.Setup(x => x.GetWorkspaceSettings(workspace.Id, It.IsAny<CancellationToken>())).Returns(slow.Task);
        SettingsViewModel settings = Settings();

        Assert.False(settings.SavedPrompts.AddCommand.CanExecute(null));

        slow.SetResult(Current);
        await Until(() => settings.SavedPrompts.AddCommand.CanExecute(null));
        Assert.Empty(settings.SavedPrompts.Rows);
    }

    [Fact]
    public async Task StatusInterval_ShowsTheWorkspacesOwnNextToTheGlobalOneAndApplies()
    {
        Session(Current with { StatusMinutes = 3, GlobalStatusMinutes = 5 });
        Accept();
        SettingsViewModel settings = Settings();
        await Until(() => settings.Instructions.Length > 0);

        Assert.Equal((3m, 5), (settings.StatusMinutes, settings.GlobalStatusMinutes));
        Assert.False(settings.HasPending);

        settings.StatusMinutes = 20;
        Assert.True(settings.HasPending);
        Assert.True(await settings.Apply());

        Assert.Equal(20, saved.Single().StatusMinutes);
    }

    [Fact]
    public async Task StatusInterval_IsClampedAndCanBeClearedToUseTheGlobalOne()
    {
        Session(Current with { StatusMinutes = 3, GlobalStatusMinutes = 5 });
        Accept();
        SettingsViewModel settings = Settings();
        await Until(() => settings.Instructions.Length > 0);

        settings.StatusMinutes = 99999;
        Assert.Equal(1440m, settings.StatusMinutes);
        settings.StatusMinutes = 0;
        Assert.Equal(1m, settings.StatusMinutes);

        settings.ClearStatusMinutesCommand.Execute(null);
        Assert.Null(settings.StatusMinutes);
        Assert.True(await settings.Apply());
        Assert.Null(saved.Single().StatusMinutes);
    }

    [Fact]
    public async Task Apply_WithoutEditsOrWithEditsThatWereUndoneSendsNothing()
    {
        Session(Current);
        Accept();
        SettingsViewModel settings = Settings();
        await Until(() => settings.HasDetails);
        Assert.True(await settings.Apply());

        settings.IsSandboxed = false;
        settings.IsSandboxed = true;
        settings.Instructions = "work in the foreground  ";

        Assert.False(settings.HasPending);
        Assert.True(await settings.Apply());
        Assert.Empty(saved);
    }

    [Fact]
    public async Task Apply_WhenTheServerRefuses_ShowsTheReasonAndKeepsTheEditsPending()
    {
        Session(Current);
        connection.Setup(x => x.SetWorkspaceSettings(workspace.Id, It.IsAny<WorkspaceSettings>(), It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("The sandbox cannot be turned off with this provider."));
        SettingsViewModel settings = Settings();
        await Until(() => settings.HasDetails);
        settings.IsSandboxed = false;

        bool applied = await settings.Apply();

        Assert.False(applied);
        Assert.Equal("The sandbox cannot be turned off with this provider.", settings.Error);
        Assert.True(settings.HasPending);
        Assert.False(settings.IsSandboxed);
    }

    [Fact]
    public async Task Apply_TakesBackARefusedTrackingAndSaysWhyBesideItWhileTheOtherEditsStay()
    {
        Session(Current);
        connection.Setup(x => x.SetWorkspaceSettings(workspace.Id, It.IsAny<WorkspaceSettings>(), It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("Bring in the sessions first."));
        SettingsViewModel settings = Settings();
        await Until(() => settings.HasDetails);
        settings.IsTracked = false;
        settings.Instructions = "keep me";

        bool applied = await settings.Apply();

        Assert.False(applied);
        Assert.Equal((true, "Bring in the sessions first.", (string?)null), (settings.IsTracked, settings.TrackingError, settings.Error));
        Assert.Equal(("keep me", true), (settings.Instructions, settings.HasPending));

        settings.IsTracked = false;

        Assert.False(settings.HasTrackingError);
    }

    [Fact]
    public async Task TheTrackingSwitch_IsSentAndOnlyShowsTheCommitNameOfATrackedWorkspaceItself()
    {
        Session(Current);
        List<WorkspaceSettings> sent = [];
        connection.Setup(x => x.SetWorkspaceSettings(workspace.Id, It.IsAny<WorkspaceSettings>(), It.IsAny<CancellationToken>())).Callback((Guid _, WorkspaceSettings given, CancellationToken _) => sent.Add(given)).ReturnsAsync((Guid _, WorkspaceSettings given, CancellationToken _) => given);
        SettingsViewModel settings = Settings();
        await Until(() => settings.HasDetails);
        Assert.Equal((true, true), (settings.IsTracked, settings.ShowsCommitName));

        settings.IsTracked = false;

        Assert.Equal((true, false), (settings.HasPending, settings.ShowsCommitName));
        Assert.True(await settings.Apply());
        Assert.False(Assert.Single(sent).IsTracked);
        Assert.False(new SettingsViewModel(connection.Object, workspace with { Side = new SideSession { ParentId = Guid.NewGuid(), Name = "side" } }).ShowsCommitName);
    }

    [Fact]
    public async Task ALoadThatFinishesAfterAnEdit_KeepsTheEditAndOnlyBringsInWhatTheSessionSays()
    {
        TaskCompletionSource<WorkspaceSettings> loading = new();
        connection.Setup(x => x.GetWorkspaceSettings(workspace.Id, It.IsAny<CancellationToken>())).Returns(loading.Task);
        SettingsViewModel settings = Settings();

        settings.IsSandboxed = false;
        loading.SetResult(Current);
        await Until(() => settings.HasDetails);

        Assert.False(settings.IsSandboxed);
        Assert.True(settings.HasPending);
        Assert.Equal(["Provider", "Model"], settings.Details.Select(line => line.Name));
    }

    [Fact]
    public async Task Reload_KeepsEditsThatWereNotAppliedAndOtherwiseReadsTheSessionAgain()
    {
        Session(Current);
        SettingsViewModel settings = Settings();
        await Until(() => settings.HasDetails);
        Session(Current with { Effort = "low" });

        await settings.Reload();
        Assert.Equal("low", settings.Run.SelectedEffort!.Value);

        settings.IsSandboxed = false;
        Session(Current with { Effort = "max" });
        await settings.Reload();

        Assert.Equal(("low", false), (settings.Run.SelectedEffort!.Value, settings.IsSandboxed));
    }

    [Fact]
    public async Task ASessionThatCannotBeRead_ShowsTheReason()
    {
        connection.Setup(x => x.GetWorkspaceSettings(workspace.Id, It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("Codex could not be started."));

        SettingsViewModel settings = Settings();
        await Until(() => settings.HasError);

        Assert.Equal("Codex could not be started.", settings.Error);
        Assert.False(settings.HasDetails);
    }

    [Fact]
    public async Task Apply_SendsNothingWhenTheSettingsWereNeverReadFromTheServerEvenAfterAnEdit()
    {
        connection.Setup(x => x.GetWorkspaceSettings(workspace.Id, It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("down"));
        Accept();
        SettingsViewModel settings = new(connection.Object, workspace);
        await Task.Delay(100);

        settings.IsWebAllowed = true;
        settings.Instructions = "typed on top of defaults";

        Assert.True(await settings.Apply());
        Assert.Empty(saved);
    }

    [Fact]
    public async Task Load_PutsAnEditMadeBeforeTheFirstReadFinishedOnTopOfTheServersSettingsAndNeverOnTopOfDefaults()
    {
        TaskCompletionSource<WorkspaceSettings> read = new();
        connection.Setup(x => x.GetWorkspaceSettings(workspace.Id, It.IsAny<CancellationToken>())).Returns(read.Task);
        Accept();
        Listed();
        SettingsViewModel settings = new(connection.Object, workspace);

        settings.Run.SelectedModel = settings.Run.Models.Single(choice => choice.Value == "luna");
        read.SetResult(Current);
        await Until(() => settings.IsSandboxed);

        Assert.True(settings.HasPending);
        Assert.Equal(("luna", "high", true, true, "work in the foreground"), (settings.Run.SelectedModel!.Value, settings.Run.SelectedEffort!.Value, settings.IsSandboxed, settings.IsWebAllowed, settings.Instructions));
        Assert.True(await settings.Apply());
        WorkspaceSettings sent = Assert.Single(saved);
        Assert.Equal(("luna", "high", true, true, "work in the foreground"), (sent.Model, sent.Effort, sent.IsSandboxed, sent.IsWebAllowed, sent.Instructions));
    }

    [Fact]
    public async Task Apply_AfterTheFirstReadSendsTheServersSettingsWithOnlyTheEditChanged()
    {
        Session(Current);
        Accept();
        SettingsViewModel settings = new(connection.Object, workspace);
        await Until(() => settings.IsSandboxed);

        settings.IsImageGenerationAllowed = true;

        Assert.True(await settings.Apply());
        WorkspaceSettings sent = Assert.Single(saved);
        Assert.Equal(("high", true, true, true), (sent.Effort, sent.IsSandboxed, sent.IsWebAllowed, sent.IsImageGenerationAllowed));
    }

    [Fact]
    public async Task CommitNameAndEmail_ArePendingUntilAppliedAndOfferedWhereTheWorkspaceIsTracked()
    {
        Session(Current);
        Accept();
        SettingsViewModel settings = Settings();
        await Until(() => settings.Instructions.Length > 0);

        settings.CommitName = string.Empty;
        Assert.False(settings.HasPending);
        settings.CommitName = "Boss";
        settings.CommitEmail = "boss@example.com";

        Assert.True(settings.IsTracked);
        Assert.True(settings.HasPending);
        Assert.Equal(("Boss", "boss@example.com"), (settings.CommitName, settings.CommitEmail));
    }
}
