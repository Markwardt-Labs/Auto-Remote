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
    public void ACompleteChangeCanBeMergedUnlessTheGuestKeyMayNot()
    {
        Assert.True(Complete(false).CanMerge);
        Assert.False(Complete(true).CanMerge);
    }
}
