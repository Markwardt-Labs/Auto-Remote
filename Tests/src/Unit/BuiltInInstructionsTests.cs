namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class BuiltInInstructionsTests
{
    private readonly BuiltInInstructions instructions = new();

    [Fact]
    public void Compose_PutsANoteBehindTheInstructions() => Assert.Equal($"{instructions.Compose()}\n\nYou are a side session.", instructions.Compose("You are a side session."));

    [Theory]
    [InlineData(null, null)]
    [InlineData("  ", null)]
    [InlineData("be brief", "be brief")]
    [InlineData("  be brief  ", "be brief")]
    public void Visible_LeavesWhatDoesNotStartWithTheBuiltInInstructions(string? stored, string? expected) => Assert.Equal(expected, instructions.Visible(stored));

    [Theory]
    [InlineData("\n\nbe brief ", "be brief")]
    [InlineData("\n\nbe brief\n\nand kind", "be brief\n\nand kind")]
    [InlineData("", null)]
    public void Visible_TakesTheBlockOfAnEarlierReleaseOffTheFrontWhateverItSays(string own, string? expected)
        => Assert.Equal(expected, instructions.Visible($"<auto-remote-instructions>\nAny wording, at least once every 5 minutes.\n\nYou are a side session.\n</auto-remote-instructions>{own}"));

    [Fact]
    public void Visible_LeavesABlockThatIsNotAtTheFrontOrHasNoEnd()
    {
        Assert.Equal("first <auto-remote-instructions>\nx\n</auto-remote-instructions>", instructions.Visible("first <auto-remote-instructions>\nx\n</auto-remote-instructions>"));
        Assert.Equal("<auto-remote-instructions>\nx", instructions.Visible("<auto-remote-instructions>\nx"));
    }

    [Fact]
    public void Visible_TakesTheOlderBuiltInWordingOffToo()
    {
        string earlier = "Do all of the work yourself, in the foreground. Never use subagents, background tasks, background commands, scheduled or recurring work. Run every command to completion and wait for it, and only reply once all of the work is finished. While you work, write a short status update as a normal message, saying what you have done and what comes next, at least once every five minutes so the user can follow along; split the work so that no single step runs much longer than five minutes.";

        Assert.Null(instructions.Visible(earlier));
        Assert.Equal("be brief", instructions.Visible($"{earlier}\n\nbe brief"));
    }

    [Fact]
    public void Compose_TellsTheAiToKeepItsTurnOpenAndRunLongWorkInTheBackgroundAndLeavesTheStatusIntervalToLiveAi()
    {
        string text = instructions.Compose();

        Assert.Contains("in the foreground", text);
        Assert.Contains("your turn stays open until all of the work is finished", text);
        Assert.Contains("may take more than about a minute in the background", text);
        Assert.Contains("background option of the shell and delegate tools", text);
        Assert.Contains("task_wait, task_output and task_stop", text);
        Assert.Contains("wait for every background task and helper to end", text);
        Assert.Contains("never leave anything running after your reply", text);
        Assert.Contains("Never use scheduled or recurring work", text);
        Assert.Contains("call report_unfinished", text);
        Assert.DoesNotMatch("[0-9]+ minutes", text);
    }
}
