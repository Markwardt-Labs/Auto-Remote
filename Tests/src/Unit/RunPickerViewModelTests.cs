namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class RunPickerViewModelTests
{
    private int changes;

    private RunPickerViewModel Picker(bool hasDefault, RunChoice? workspace = null, AiService service = AiService.ClaudeCode)
    {
        RunPickerViewModel picker = new(hasDefault);
        picker.Changed += () => changes++;
        picker.List(new TestModels().Of(service, workspace));
        return picker;
    }

    private Choice<string?> Item(IReadOnlyList<Choice<string?>> items, string? value) => items.Single(item => item.Value == value);

    [Fact]
    public void WhatCanBeLeftToTheWorkspaceStartsAtDefaultAndOffersTheEffortsOfWhatTheWorkspaceRuns()
    {
        RunPickerViewModel picker = Picker(true, new RunChoice { Model = "sonnet" });

        Assert.Equal(["Default", "Fable", "Opus", "Sonnet", "Haiku"], picker.Models.Select(item => item.Name));
        Assert.Equal(["Default", "Low", "Medium", "High", "Extra High", "Max"], picker.Efforts.Select(item => item.Name));
        Assert.Equal(("Default", "Default", false, true), (picker.SelectedModel!.Name, picker.SelectedEffort!.Name, picker.ShowVersion, picker.ShowEffort));
        Assert.Equal(RunChoice.Default, picker.Choice);
    }

    [Fact]
    public void TheVersionShowsOnlyForAModelThatHasSeveralAndStartsAtTheLatest()
    {
        RunPickerViewModel picker = Picker(true);

        picker.SelectedModel = Item(picker.Models, "opus");

        Assert.Equal(["Latest (5.6)", "5.6", "5.5"], picker.Versions.Select(item => item.Name));
        Assert.Equal((true, "Latest (5.6)"), (picker.ShowVersion, picker.SelectedVersion!.Name));

        picker.SelectedModel = Item(picker.Models, "sonnet");

        Assert.False(picker.ShowVersion);
        Assert.Equal(2, changes);
    }

    [Fact]
    public void AnotherModelRunsItsLatestVersionAndKeepsTheEffortOrTakesTheNextOneDown()
    {
        RunPickerViewModel picker = Picker(false, service: AiService.Codex);
        picker.Show(new RunChoice { Model = "sol", Version = "5.6", Effort = "ultra" });

        picker.SelectedModel = Item(picker.Models, "terra");

        Assert.Equal(new RunChoice { Model = "terra", Effort = "max" }, picker.Choice);

        picker.SelectedModel = Item(picker.Models, "luna");

        Assert.Equal(new RunChoice { Model = "luna", Effort = "high" }, picker.Choice);
        Assert.Equal(["Low", "Medium", "High"], picker.Efforts.Select(item => item.Name));
    }

    [Fact]
    public void WhatWasChosenBeforeStaysListedWhenTheProviderNoLongerOffersIt()
    {
        RunPickerViewModel picker = Picker(false);

        picker.Show(new RunChoice { Model = "mythos", Version = "4", Effort = "extreme" });

        Assert.Equal(("Mythos", "4", "Extreme"), (picker.SelectedModel!.Name, picker.SelectedVersion!.Name, picker.SelectedEffort!.Name));
        Assert.Equal(["Latest", "4"], picker.Versions.Select(item => item.Name));
        Assert.Equal(0, changes);
    }

    [Fact]
    public void ALocalModelMayBeNamedWithoutItsProvider()
    {
        RunPickerViewModel picker = Picker(false, service: AiService.Local);

        picker.Show(new RunChoice { Model = "qwen3:8b" });

        Assert.Equal("ollama/qwen3:8b", picker.SelectedModel!.Value);
        Assert.Equal(["Low", "High"], picker.Efforts.Select(item => item.Name));
    }

    [Fact]
    public void WhatAComboBoxWritesBackWhileItsItemsChangeIsNoPick()
    {
        RunPickerViewModel picker = Picker(true);
        picker.SelectedModel = Item(picker.Models, "opus");
        picker.SelectedVersion = Item(picker.Versions, "5.5");
        changes = 0;

        picker.SelectedModel = null;
        picker.SelectedVersion = null;
        picker.SelectedEffort = null;
        picker.SelectedModel = picker.SelectedModel;

        Assert.Equal(new RunChoice { Model = "opus", Version = "5.5" }, picker.Choice);
        Assert.Equal(0, changes);
    }

    [Fact]
    public void AModelWithoutLevelsShowsNoEffort()
    {
        RunPickerViewModel picker = Picker(false);

        picker.Show(new RunChoice { Model = "haiku" });

        Assert.False(picker.ShowEffort);
    }
}
