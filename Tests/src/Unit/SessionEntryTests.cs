namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class SessionEntryTests
{
    [Fact]
    public void ASpeculationCanNeitherBeOpenedNorManagedButCanBeDeleted()
    {
        SessionEntry speculation = new() { Id = Guid.NewGuid(), Name = "Speculation", Status = "Answering", Side = new SideSession { ParentId = Guid.NewGuid(), Name = "Speculation", IsSpeculation = true } };
        SessionEntry ordinary = speculation with { Side = speculation.Side! with { IsSpeculation = false } };

        Assert.Equal((false, false, true, true), (speculation.CanOpen, speculation.CanManage, speculation.CanDelete, speculation.HasActions));
        Assert.Equal((true, true), (ordinary.CanOpen, ordinary.CanManage));
    }
}
