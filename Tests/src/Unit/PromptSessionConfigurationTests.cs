namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class PromptSessionConfigurationTests
{
    private readonly IPromptSessionConfiguration configuration = new FakePromptSession().Configuration;

    [Fact]
    public void Choice_OfASessionThatLeavesBothToLiveAi_NamesNothing()
    {
        Assert.Equal(RunChoice.Default, configuration.Choice);
    }

    [Fact]
    public void Run_WithNames_SetsThem()
    {
        configuration.Run(new RunChoice { Model = "opus", Version = "5.5", Effort = "xhigh" });

        Assert.Equal((PromptModelTarget.Named("opus", "5.5"), PromptEffortTarget.Named("xhigh")), (configuration.Model, configuration.Effort));
        Assert.Equal(new RunChoice { Model = "opus", Version = "5.5", Effort = "xhigh" }, configuration.Choice);
    }

    [Fact]
    public void Run_WithNothingAfterNames_LeavesBothToLiveAiAgain()
    {
        configuration.Run(new RunChoice { Model = "opus", Effort = "low" });

        configuration.Run(RunChoice.Default);

        Assert.Equal((PromptModelTarget.Capable(PromptCapability.Strong), PromptEffortTarget.At(PromptEffort.High)), (configuration.Model, configuration.Effort));
    }

    [Fact]
    public void Run_WithNothing_KeepsTheGeneralChoices()
    {
        configuration.Model = PromptCapability.Fast;
        configuration.Effort = PromptEffort.Low;

        configuration.Run(RunChoice.Default);

        Assert.Equal((PromptModelTarget.Capable(PromptCapability.Fast), PromptEffortTarget.At(PromptEffort.Low)), (configuration.Model, configuration.Effort));
    }
}
