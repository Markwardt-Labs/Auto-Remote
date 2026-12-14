namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class RunChoiceTests
{
    [Theory]
    [InlineData("plain message", null, null)]
    [InlineData("go\nRun with capability: Strong", AiCapability.Strong, null)]
    [InlineData("go\r\nRun with effort: Low\r", null, AiEffort.Low)]
    [InlineData("go\nRun with capability: Fast\nRun with effort: Max\nAttached file: /data/a.txt", AiCapability.Fast, AiEffort.Max)]
    [InlineData("Run with effort: Low\nRun with effort: High", null, AiEffort.High)]
    [InlineData("Run with capability: Strong\nand then more text", null, null)]
    [InlineData("go\nRun with capability: Huge", null, null)]
    [InlineData("go\nRun with capability: 2", null, null)]
    public void Of_ReadsTheLinesAtTheEndOfAMessage(string message, AiCapability? capability, AiEffort? effort)
    {
        Assert.Equal(new RunChoice { Capability = capability, Effort = effort }, RunChoice.Of(message));
    }

    [Fact]
    public void Lines_CarryWhatIsChosenAndReadBackAsTheSame()
    {
        RunChoice chosen = new() { Capability = AiCapability.Max, Effort = AiEffort.Medium };

        Assert.Equal("Run with capability: Max\nRun with effort: Medium", chosen.Lines);
        Assert.Equal("Max capability, Medium effort", chosen.Label);
        Assert.Equal(chosen, RunChoice.Of("go\n" + chosen.Lines));
        Assert.Equal((string.Empty, string.Empty), (RunChoice.Default.Lines, RunChoice.Default.Label));
    }

    [Fact]
    public void TheLinesAreNoPartOfTheTextOfAMessage()
    {
        string prompt = "look\nRun with effort: High\nAttached file: /data/1a2b3c4d-a.txt";

        Assert.Equal(("look", "Run with effort: High\nAttached file: /data/1a2b3c4d-a.txt"), PromptPart.Split(prompt));

        MessageParts parts = MessageParts.Parse(prompt);

        Assert.Equal(("look", "a.txt", AiEffort.High), (parts.Body, Assert.Single(parts.Files).Name, parts.Run.Effort));
    }
}
