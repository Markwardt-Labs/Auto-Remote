namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class GuestPermissionsTests
{
    private readonly GuestPermissions permissions = new();

    private readonly Guid workspaceId = Guid.NewGuid();

    [Fact]
    public void EveryCommandHasExactlyOneDecision()
    {
        foreach (RemoteCommand command in Enum.GetValues<RemoteCommand>())
        {
            int decisions = new[] { permissions.Reporting.Contains(command), permissions.Scoped.Contains(command), permissions.Administering.Contains(command), permissions.Managing.Contains(command), permissions.Profile.Contains(command), permissions.Unscoped.Contains(command), permissions.Denied.Contains(command) }.Count(decided => decided);

            Assert.True(decisions == 1, $"{command} has {decisions} decisions in the guest permission table; every command needs exactly one.");
        }
    }

    [Theory]
    [InlineData(RemoteCommand.SetWorkspaceSettings)]
    [InlineData(RemoteCommand.GetWorkspaceSettings)]
    [InlineData(RemoteCommand.SetAiEnvironment)]
    [InlineData(RemoteCommand.GetAiEnvironment)]
    [InlineData(RemoteCommand.CreateWorkspace)]
    [InlineData(RemoteCommand.DeleteWorkspace)]
    [InlineData(RemoteCommand.RenameWorkspace)]
    [InlineData(RemoteCommand.ListFolders)]
    [InlineData(RemoteCommand.UpdateServer)]
    [InlineData(RemoteCommand.CreateGuestKey)]
    [InlineData(RemoteCommand.ListGuestKeys)]
    [InlineData(RemoteCommand.RevokeGuestKey)]
    [InlineData(RemoteCommand.GetResources)]
    [InlineData(RemoteCommand.SetTracking)]
    [InlineData(RemoteCommand.GitSetIdentity)]
    [InlineData(RemoteCommand.MakeIsolated)]
    [InlineData(RemoteCommand.ResetToSnapshot)]
    [InlineData(RemoteCommand.SetGitCredential)]
    public void SettingsOtherWorkspacesAccountsUpdatesAndKeyManagementAreRefusedEvenForTheGuestsWorkspace(RemoteCommand command) => Assert.NotNull(permissions.Refusal(new RemoteRequest { Id = 1, Command = command, WorkspaceId = workspaceId }, workspaceId));

    [Theory]
    [InlineData(RemoteCommand.Prompt)]
    [InlineData(RemoteCommand.StopWorkspace)]
    [InlineData(RemoteCommand.PauseWorkspace)]
    [InlineData(RemoteCommand.ResumeAutomation)]
    [InlineData(RemoteCommand.QueueInput)]
    [InlineData(RemoteCommand.SaveInput)]
    [InlineData(RemoteCommand.ReadFile)]
    [InlineData(RemoteCommand.RunScript)]
    [InlineData(RemoteCommand.GetGitStatus)]
    [InlineData(RemoteCommand.ListModels)]
    public void ThePromptingStoppingQueueDraftFileScriptAndGitStatusCommandsAreAllowedForTheGuestsWorkspaceOnly(RemoteCommand command)
    {
        Assert.Null(permissions.Refusal(new RemoteRequest { Id = 1, Command = command, WorkspaceId = workspaceId }, workspaceId));
        Assert.NotNull(permissions.Refusal(new RemoteRequest { Id = 1, Command = command, WorkspaceId = Guid.NewGuid() }, workspaceId));
        Assert.NotNull(permissions.Refusal(new RemoteRequest { Id = 1, Command = command }, workspaceId));
    }

    [Fact]
    public void ListingWorkspacesNeedsNoWorkspaceAndTheAnswerIsNarrowedToTheGuestsOne()
    {
        Guid other = Guid.NewGuid();
        WorkspaceGroup group = new() { Id = Guid.NewGuid(), Name = "G" };
        WorkspaceCatalog catalog = new()
        {
            IsSandboxPartial = true,
            Groups = [group],
            Workspaces = [new WorkspaceInfo { Id = workspaceId, Folder = "/a", GroupId = group.Id }, new WorkspaceInfo { Id = other, Folder = "/b" }],
            Sessions = [new WorkspaceInfo { Id = Guid.NewGuid(), Folder = "/c" }],
            Busy = [workspaceId, other],
            Looping = [other],
            Queued = [workspaceId],
            Finished = [new FinishedWorkspace { WorkspaceId = other, At = DateTimeOffset.UtcNow }, new FinishedWorkspace { WorkspaceId = workspaceId, At = DateTimeOffset.UtcNow }]
        };

        WorkspaceCatalog narrowed = permissions.Narrow(catalog, workspaceId);

        Assert.Null(permissions.Refusal(new RemoteRequest { Id = 1, Command = RemoteCommand.ListWorkspaces }, workspaceId));
        Assert.Empty(narrowed.Groups);
        Assert.Equal(workspaceId, Assert.Single(narrowed.Workspaces).Id);
        Assert.Null(narrowed.Workspaces[0].GroupId);
        Assert.Empty(narrowed.Sessions);
        Assert.Equal([workspaceId], narrowed.Busy);
        Assert.Empty(narrowed.Looping);
        Assert.Equal([workspaceId], narrowed.Queued);
        Assert.Equal(workspaceId, Assert.Single(narrowed.Finished).WorkspaceId);
        Assert.True(narrowed.IsSandboxPartial);
    }

    [Fact]
    public void AGuestOnlySeesTheEventsOfItsWorkspace()
    {
        Assert.True(permissions.Sees(new RemoteEvent { Kind = RemoteEventKind.MessageAdded, WorkspaceId = workspaceId }, workspaceId));
        Assert.False(permissions.Sees(new RemoteEvent { Kind = RemoteEventKind.MessageAdded, WorkspaceId = Guid.NewGuid() }, workspaceId));
        Assert.False(permissions.Sees(new RemoteEvent { Kind = RemoteEventKind.Failed, WorkspaceId = Guid.Empty }, workspaceId));
    }

    [Theory]
    [InlineData(RemoteCommand.GetGitHistory)]
    [InlineData(RemoteCommand.GetGitDiff)]
    [InlineData(RemoteCommand.GitCommit)]
    [InlineData(RemoteCommand.GitReset)]
    [InlineData(RemoteCommand.GitCheckout)]
    [InlineData(RemoteCommand.GitMerge)]
    [InlineData(RemoteCommand.GitSync)]
    [InlineData(RemoteCommand.GitSetRemote)]
    [InlineData(RemoteCommand.CreateSideSession)]
    [InlineData(RemoteCommand.Speculate)]
    [InlineData(RemoteCommand.DeleteSideSession)]
    [InlineData(RemoteCommand.IntegrateSideSession)]
    [InlineData(RemoteCommand.GetSessionDiff)]
    [InlineData(RemoteCommand.StartLoop)]
    [InlineData(RemoteCommand.UpdateLoop)]
    [InlineData(RemoteCommand.CancelLoop)]
    [InlineData(RemoteCommand.StartChange)]
    [InlineData(RemoteCommand.SetChangeComplete)]
    public void GitSessionAndLoopCommandsAreAllowedForTheGuestsWorkspaceAndItsSessionsOnly(RemoteCommand command)
    {
        Guid session = Guid.NewGuid();
        GuestPermissions scoped = new(id => id == session ? workspaceId : null);

        Assert.Null(scoped.Refusal(new RemoteRequest { Id = 1, Command = command, WorkspaceId = workspaceId }, workspaceId));
        Assert.Null(scoped.Refusal(new RemoteRequest { Id = 1, Command = command, WorkspaceId = session }, workspaceId));
        Assert.NotNull(scoped.Refusal(new RemoteRequest { Id = 1, Command = command, WorkspaceId = Guid.NewGuid() }, workspaceId));
        Assert.NotNull(scoped.Refusal(new RemoteRequest { Id = 1, Command = command }, workspaceId));
    }

    [Fact]
    public void AGuestFromDeveloperUpMergesAChange()
    {
        RemoteRequest request = new() { Id = 1, Command = RemoteCommand.MergeChange, WorkspaceId = workspaceId };

        Assert.NotNull(permissions.Refusal(request, workspaceId, new GuestAccess(GuestLevel.Reporter)));
        Assert.Null(permissions.Refusal(request, workspaceId));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EveryLevelMayDoWhatTheLevelBelowItMay(bool managed)
    {
        GuestLevel[] levels = Enum.GetValues<GuestLevel>();

        foreach (RemoteCommand command in Enum.GetValues<RemoteCommand>())
        {
            bool[] allowed = [.. levels.Select(level => permissions.Refusal(new RemoteRequest { Id = 1, Command = command, WorkspaceId = workspaceId }, workspaceId, new GuestAccess(level, managed)) is null)];

            Assert.True(allowed.SequenceEqual(allowed.Order()), $"{command} is refused to a level above one that may send it.");
        }
    }

    [Fact]
    public void AGuestSeesTheSessionsOfItsWorkspaceTheirEventsAndThatTheListChangedButNothingOfAnother()
    {
        Guid session = Guid.NewGuid();
        Guid foreign = Guid.NewGuid();
        GuestPermissions scoped = new(id => id == session ? workspaceId : id == foreign ? Guid.NewGuid() : null);
        SideSession Side(Guid parent) => new() { ParentId = parent, Name = "s" };
        WorkspaceCatalog catalog = new()
        {
            Groups = [],
            Workspaces = [new WorkspaceInfo { Id = workspaceId, Folder = "/a" }],
            Sessions = [new WorkspaceInfo { Id = session, Folder = "/s", Side = Side(workspaceId) }, new WorkspaceInfo { Id = foreign, Folder = "/f", Side = Side(Guid.NewGuid()) }],
            Busy = [session, foreign]
        };

        WorkspaceCatalog narrowed = scoped.Narrow(catalog, workspaceId);

        Assert.Equal(session, Assert.Single(narrowed.Sessions).Id);
        Assert.Equal([session], narrowed.Busy);
        Assert.True(scoped.Sees(new RemoteEvent { Kind = RemoteEventKind.StateChanged, WorkspaceId = session }, workspaceId));
        Assert.False(scoped.Sees(new RemoteEvent { Kind = RemoteEventKind.StateChanged, WorkspaceId = foreign }, workspaceId));
        Assert.True(scoped.Sees(new RemoteEvent { Kind = RemoteEventKind.WorkspacesChanged, WorkspaceId = Guid.Empty }, workspaceId));
    }

    [Theory]
    [InlineData(RemoteCommand.ListChanges)]
    [InlineData(RemoteCommand.GetChange)]
    [InlineData(RemoteCommand.CreateChange)]
    [InlineData(RemoteCommand.CommentChange)]
    [InlineData(RemoteCommand.EditPreparedPrompt)]
    public void EveryLevelReportsChangesCommentsAndEditsPromptsOfItsWorkspaceOnly(RemoteCommand command)
    {
        foreach (GuestLevel level in Enum.GetValues<GuestLevel>())
        {
            Assert.Null(permissions.Refusal(new RemoteRequest { Id = 1, Command = command, WorkspaceId = workspaceId }, workspaceId, new GuestAccess(level)));
            Assert.NotNull(permissions.Refusal(new RemoteRequest { Id = 1, Command = command, WorkspaceId = Guid.NewGuid() }, workspaceId, new GuestAccess(level)));
        }
    }

    [Fact]
    public void AReporterMayDoNothingButReport()
    {
        foreach (RemoteCommand command in Enum.GetValues<RemoteCommand>().Where(command => !permissions.Reporting.Contains(command) && !permissions.Profile.Contains(command)))
        {
            Assert.NotNull(permissions.Refusal(new RemoteRequest { Id = 1, Command = command, WorkspaceId = workspaceId }, workspaceId, new GuestAccess(GuestLevel.Reporter, true)));
        }
    }

    [Theory]
    [InlineData(RemoteCommand.GetWorkspaceSettings)]
    [InlineData(RemoteCommand.SetWorkspaceSettings)]
    [InlineData(RemoteCommand.SetAccountSettings)]
    public void SettingsAreForAnAdminAccount(RemoteCommand command)
    {
        RemoteRequest request = new() { Id = 1, Command = command, WorkspaceId = workspaceId };

        Assert.Null(permissions.Refusal(request, workspaceId, new GuestAccess(GuestLevel.Admin, true)));
        Assert.NotNull(permissions.Refusal(request, workspaceId, new GuestAccess(GuestLevel.Admin)));
        Assert.NotNull(permissions.Refusal(request, workspaceId, new GuestAccess(GuestLevel.Manager, true)));
        Assert.NotNull(permissions.Refusal(request with { WorkspaceId = Guid.NewGuid() }, workspaceId, new GuestAccess(GuestLevel.Admin, true)));
    }

    [Theory]
    [InlineData(RemoteCommand.ListMembers)]
    [InlineData(RemoteCommand.SetMemberLevel)]
    [InlineData(RemoteCommand.SetMemberVerified)]
    [InlineData(RemoteCommand.ApproveMember)]
    [InlineData(RemoteCommand.SetMemberActive)]
    [InlineData(RemoteCommand.DeleteMember)]
    [InlineData(RemoteCommand.CreatePasswordReset)]
    [InlineData(RemoteCommand.CreateInvite)]
    [InlineData(RemoteCommand.UpdateInvite)]
    [InlineData(RemoteCommand.RevokeInvite)]
    public void MembersAndInvitesAreForAnAccountFromManagerUp(RemoteCommand command)
    {
        RemoteRequest request = new() { Id = 1, Command = command, WorkspaceId = workspaceId };

        Assert.Null(permissions.Refusal(request, workspaceId, new GuestAccess(GuestLevel.Manager, true)));
        Assert.Null(permissions.Refusal(request, workspaceId, new GuestAccess(GuestLevel.Admin, true)));
        Assert.NotNull(permissions.Refusal(request, workspaceId, new GuestAccess(GuestLevel.Developer, true)));
        Assert.NotNull(permissions.Refusal(request, workspaceId, new GuestAccess(GuestLevel.Manager)));
        Assert.NotNull(permissions.Refusal(request with { WorkspaceId = Guid.NewGuid() }, workspaceId, new GuestAccess(GuestLevel.Manager, true)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SomeoneWithoutAnAccountReadsTheChangesAndWritesOnlyWhereAllowed(bool canWrite)
    {
        GuestAccess anonymous = new(GuestLevel.Reporter, false, true, canWrite);

        foreach (RemoteCommand command in Enum.GetValues<RemoteCommand>())
        {
            bool expected = (canWrite ? permissions.Reporting : permissions.Viewing).Contains(command);

            Assert.Equal(expected, permissions.Refusal(new RemoteRequest { Id = 1, Command = command, WorkspaceId = workspaceId }, workspaceId, anonymous) is null);
            Assert.NotNull(permissions.Refusal(new RemoteRequest { Id = 1, Command = command, WorkspaceId = Guid.NewGuid() }, workspaceId, anonymous));
        }
    }

    [Theory]
    [InlineData(RemoteCommand.UpdateProfile)]
    [InlineData(RemoteCommand.SignOut)]
    public void EveryAccountMayChangeItsOwnProfileAndSignOut(RemoteCommand command)
    {
        RemoteRequest request = new() { Id = 1, Command = command, WorkspaceId = workspaceId };

        foreach (GuestLevel level in Enum.GetValues<GuestLevel>())
        {
            Assert.Null(permissions.Refusal(request, workspaceId, new GuestAccess(level, true)));
            Assert.NotNull(permissions.Refusal(request, workspaceId, new GuestAccess(level)));
            Assert.NotNull(permissions.Refusal(request with { WorkspaceId = Guid.NewGuid() }, workspaceId, new GuestAccess(level, true)));
        }
    }

    [Theory]
    [InlineData(GuestLevel.Reporter, false)]
    [InlineData(GuestLevel.Developer, false)]
    [InlineData(GuestLevel.Manager, true)]
    [InlineData(GuestLevel.Admin, true)]
    public void ChangesOfTheMembersAreToldFromManagerUp(GuestLevel level, bool seen) => Assert.Equal(seen, permissions.Sees(new RemoteEvent { Kind = RemoteEventKind.MembersChanged, WorkspaceId = workspaceId }, workspaceId, level));

    [Theory]
    [InlineData(RemoteEventKind.MessageAdded, false)]
    [InlineData(RemoteEventKind.FilesChanged, false)]
    [InlineData(RemoteEventKind.ScriptOutput, false)]
    [InlineData(RemoteEventKind.MessageDelta, false)]
    [InlineData(RemoteEventKind.WorkspacesChanged, false)]
    [InlineData(RemoteEventKind.TrackerChanged, true)]
    [InlineData(RemoteEventKind.PreparedPromptEdited, true)]
    public void AReporterIsToldOfTheTrackerOnly(RemoteEventKind kind, bool seen)
    {
        Assert.Equal(seen, permissions.Sees(new RemoteEvent { Kind = kind, WorkspaceId = workspaceId }, workspaceId, GuestLevel.Reporter));
        Assert.False(permissions.Sees(new RemoteEvent { Kind = kind, WorkspaceId = Guid.NewGuid() }, workspaceId, GuestLevel.Reporter));
    }
}
