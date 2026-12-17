namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class SessionEntryTests
{
    private SessionEntry Complete(bool denied) => new()
    {
        Id = Guid.NewGuid(),
        Name = "Add login",
        Status = "Complete",
        IsMergeDenied = denied,
        Side = new SideSession { ParentId = Guid.NewGuid(), Name = "change", Title = "Add login", IsComplete = true }
    };

    [Fact]
    public void ASpeculationCanNeitherBeOpenedNorManagedButCanBeDeleted()
    {
        SessionEntry speculation = new() { Id = Guid.NewGuid(), Name = "Speculation", Status = "Answering", Side = new SideSession { ParentId = Guid.NewGuid(), Name = "Speculation", IsSpeculation = true } };
        SessionEntry ordinary = speculation with { Side = speculation.Side! with { IsSpeculation = false } };

        Assert.Equal((false, false, true, true), (speculation.CanOpen, speculation.CanManage, speculation.CanDelete, speculation.HasActions));
        Assert.Equal((true, true), (ordinary.CanOpen, ordinary.CanManage));
    }

    [Fact]
    public void ACompleteChangeCanBeMergedUnlessTheGuestKeyMayNot()
    {
        Assert.True(Complete(false).CanMerge);
        Assert.False(Complete(true).CanMerge);
    }
}
