namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class LinkNamesTests
{
    private readonly LinkNames names = new();

    [Theory]
    [InlineData("/work/app", "app")]
    [InlineData("/work/My App/", "my-app")]
    [InlineData("/work/_Auto.Remote_(old)", "auto-remote-old")]
    [InlineData("/work/café", "cafe")]
    [InlineData("/work/日本", "workspace")]
    [InlineData("/", "workspace")]
    public void Suggest_NamesAWorkspaceAfterItsFolder(string folder, string expected) => Assert.Equal(expected, names.Suggest(folder, new HashSet<string>()));

    [Fact]
    public void Suggest_NumbersANameThatIsTaken() => Assert.Equal("app-3", names.Suggest("/work/app", new HashSet<string> { "app", "app-2" }));

    [Fact]
    public void Suggest_KeepsALongNameShortEnoughForItsNumber()
    {
        string name = names.Suggest($"/work/{new string('a', 200)}", new HashSet<string>());

        Assert.True(names.IsValid(name));
        Assert.True(names.IsValid(names.Suggest($"/work/{new string('a', 200)}", new HashSet<string> { name })));
    }

    [Theory]
    [InlineData("app", true)]
    [InlineData("a-1-", true)]
    [InlineData("", false)]
    [InlineData("App", false)]
    [InlineData("index.html", false)]
    [InlineData("é", false)]
    public void IsValid_TakesLowercaseLettersDigitsAndHyphens(string name, bool valid) => Assert.Equal(valid, names.IsValid(name));
}
