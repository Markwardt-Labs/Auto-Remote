namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class PasswordHasherTests
{
    private readonly PasswordHasher hasher = new(1000);

    [Fact]
    public void Verify_TakesOnlyThePasswordThatWasHashed()
    {
        string stored = hasher.Hash("correct horse");

        Assert.True(hasher.Verify("correct horse", stored));
        Assert.False(hasher.Verify("correct horsf", stored));
        Assert.DoesNotContain("correct horse", stored);
        Assert.NotEqual(stored, hasher.Hash("correct horse"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("nonsense")]
    [InlineData("0.a.b")]
    public void Verify_RefusesWhereNothingUsableIsStored(string? stored) => Assert.False(hasher.Verify("password", stored));
}
