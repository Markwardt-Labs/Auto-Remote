namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class PromptPartTests
{
    private readonly SavedPrompt review = new() { Id = Guid.NewGuid(), Name = "Review", Prompt = "review it" };

    private PromptPart Own(string text) => new() { Text = text };

    [Fact]
    public void Join_SetsABlankLineBetweenThePartsThatHoldSomething()
        => Assert.Equal("review it\n\nand test it", PromptPart.Join([PromptPart.From(review), Own(string.Empty), Own("and test it")]));

    [Fact]
    public void From_TakesTheSavedPromptAsItIsWhichIsWhatItIsCalledBy()
    {
        PromptPart part = PromptPart.From(review);

        Assert.Equal((review.Id, "Review", "review it", false, "Review"), (part.SavedPromptId, part.Name, part.Text, part.IsCustom, part.Title));
        Assert.Equal((true, "Custom"), (Own("x").IsCustom, Own("x").Title));
    }

    [Fact]
    public void Of_ReadsThePartsThatMakeThePromptAlsoWithTheSpaceAroundItTrimmedAway()
    {
        PromptPart[] parts = [PromptPart.From(review with { Prompt = "  review it" }), Own("and test it\n")];

        Assert.Equal(parts, PromptPart.Of("review it\n\nand test it", parts));
        Assert.Equal(parts, PromptPart.Kept("review it\n\nand test it", parts)!);
    }

    [Theory]
    [InlineData("none")]
    [InlineData("empty")]
    [InlineData("other text")]
    [InlineData("a part without text")]
    [InlineData("no part")]
    public void Of_CountsAPromptAsTheUsersOwnWhenNothingSaysWhatItIsMadeOf(string said)
    {
        IReadOnlyList<PromptPart>? parts = said switch
        {
            "none" => null,
            "empty" => [],
            "other text" => [PromptPart.From(review)],
            "a part without text" => [new PromptPart { Text = null! }],
            _ => [null!]
        };

        Assert.Equal([Own("something else")], PromptPart.Of("something else", parts));
        Assert.Null(PromptPart.Kept("something else", parts));
    }

    [Fact]
    public void Kept_KeepsNothingAboutAPromptThatIsTheUsersOwnAsAWhole()
    {
        Assert.Null(PromptPart.Kept("typed", [Own("typed")]));
        Assert.Equal([PromptPart.From(review)], PromptPart.Kept("review it", [PromptPart.From(review)])!);
    }

    [Theory]
    [InlineData("say", "say", "")]
    [InlineData("say\nAttached file: /a\nAttached file: /b", "say", "Attached file: /a\nAttached file: /b")]
    [InlineData("Attached file: /a", "", "Attached file: /a")]
    [InlineData("say\nAttached file: ", "say\nAttached file:", "")]
    public void Split_TellsWhatIsSaidApartFromTheLinesOfItsFiles(string prompt, string body, string files)
    {
        Assert.Equal((body, files), PromptPart.Split(prompt));
        Assert.Equal(prompt.TrimEnd(), PromptPart.Attach(body, files));
    }

    [Fact]
    public void Kept_KeepsThePartsOfAPromptThatHasFilesAttached()
        => Assert.Equal([PromptPart.From(review)], PromptPart.Kept("review it\nAttached file: /a", [PromptPart.From(review)])!);

    [Fact]
    public void LoopSettings_CarryThePartsAsTheProtocolNamesThemAndNothingWhereThereAreNone()
    {
        JsonSerializerOptions options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        LoopSettings settings = new() { Prompt = "review it\n\nx", Parts = [PromptPart.From(review), Own("x")] };

        string written = JsonSerializer.Serialize(settings, options);
        LoopSettings read = JsonSerializer.Deserialize<LoopSettings>(written, options)!;

        Assert.Contains($$"""
            "parts":[{"savedPromptId":"{{review.Id}}","name":"Review","text":"review it"},{"text":"x"}]
            """.Trim(), written);
        Assert.Equal(settings.Parts, read.Parts!);
        Assert.DoesNotContain("parts", JsonSerializer.Serialize(new LoopSettings { Prompt = "x" }, options));
    }
}
