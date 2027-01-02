namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class RunChoiceTests
{
    [Theory]
    [InlineData("plain message", null, null, null)]
    [InlineData("go\nRun with model: opus", "opus", null, null)]
    [InlineData("go\nRun with model: ollama/gemma4:26b\nRun with effort: xhigh", "ollama/gemma4:26b", null, "xhigh")]
    [InlineData("go\r\nRun with effort: low\r", null, null, "low")]
    [InlineData("go\nRun with model: opus\nRun with version: 5.5\nRun with effort: max\nAttached file: /data/a.txt", "opus", "5.5", "max")]
    [InlineData("Run with effort: low\nRun with effort: high", null, null, "high")]
    [InlineData("Run with model: opus\nand then more text", null, null, null)]
    [InlineData("go\nRun with model: the best one", null, null, null)]
    [InlineData("go\nRun with version: newest", null, null, null)]
    [InlineData("go\nRun with effort: Huge", null, null, null)]
    public void Of_ReadsTheLinesAtTheEndOfAMessage(string message, string? model, string? version, string? effort)
    {
        Assert.Equal(new RunChoice { Model = model, Version = version, Effort = effort }, RunChoice.Of(message));
    }

    [Theory]
    [InlineData(AiService.ClaudeCode, "Fast", "haiku")]
    [InlineData(AiService.ClaudeCode, "Balanced", "sonnet")]
    [InlineData(AiService.ClaudeCode, "Strong", "opus")]
    [InlineData(AiService.ClaudeCode, "Max", "fable")]
    [InlineData(AiService.Codex, "Fast", "luna")]
    [InlineData(AiService.Codex, "Balanced", "terra")]
    [InlineData(AiService.Codex, "Max", "sol")]
    [InlineData(AiService.Local, "Strong", null)]
    public void For_TurnsTheCapabilityOfAnEarlierReleaseIntoTheModelItStoodFor(AiService service, string capability, string? model)
    {
        RunChoice chosen = RunChoice.Of($"go\nRun with capability: {capability}\nRun with effort: Max");

        Assert.Equal(capability, chosen.Capability);
        Assert.Equal(new RunChoice { Model = model, Effort = "max" }, chosen.For(service));
    }

    [Fact]
    public void For_NamesTheStoredEffortOfAnEarlierReleaseAsTheProvidersDo()
        => Assert.Equal(new RunChoice { Model = "sonnet", Effort = "high" }, new RunChoice { Capability = "Balanced", Effort = "High" }.For(AiService.ClaudeCode));

    [Fact]
    public void Lines_CarryWhatIsChosenAndReadBackAsTheSame()
    {
        RunChoice chosen = new() { Model = "opus", Version = "5.5", Effort = "xhigh" };

        Assert.Equal("Run with model: opus\nRun with version: 5.5\nRun with effort: xhigh", chosen.Lines);
        Assert.Equal("Opus 5.5, Extra High effort", chosen.Label);
        Assert.Equal(chosen, RunChoice.Of("go\n" + chosen.Lines));
        Assert.Equal((string.Empty, string.Empty), (RunChoice.Default.Lines, RunChoice.Default.Label));
    }

    [Fact]
    public void Lines_KeepACapabilityOfAnEarlierReleaseUntilAProviderSaysWhatItStoodFor()
    {
        RunChoice chosen = RunChoice.Of("go\nRun with capability: Strong");

        Assert.Equal("Run with capability: Strong", chosen.Lines);
        Assert.Equal("Strong capability", chosen.Label);
    }

    [Theory]
    [InlineData("opus", "5.5", "high", true)]
    [InlineData("a b", null, null, false)]
    [InlineData(null, "latest", null, false)]
    [InlineData(null, null, "Very High", false)]
    public void Problem_NamesAChoiceThatCannotBeMade(string? model, string? version, string? effort, bool fine)
    {
        Assert.Equal(fine, new RunChoice { Model = model, Version = version, Effort = effort }.Problem is null);
    }

    [Theory]
    [InlineData("xhigh", "high")]
    [InlineData("ultra", "max")]
    [InlineData("minimal", "low")]
    [InlineData("medium", "medium")]
    [InlineData("thinking", null)]
    public void Nearest_TakesTheOfferedLevelOrTheNextOneDown(string wanted, string? taken)
    {
        IReadOnlyList<string> offered = ["low", "medium", "high", "max"];

        Assert.Equal(taken, offered.Nearest(wanted));
    }

    [Fact]
    public void TheLinesAreNoPartOfTheTextOfAMessage()
    {
        string prompt = "look\nRun with effort: high\nAttached file: /data/1a2b3c4d-a.txt";

        Assert.Equal(("look", "Run with effort: high\nAttached file: /data/1a2b3c4d-a.txt"), PromptPart.Split(prompt));

        MessageParts parts = MessageParts.Parse(prompt);

        Assert.Equal(("look", "a.txt", "high"), (parts.Body, Assert.Single(parts.Files).Name, parts.Run.Effort));
    }
}
