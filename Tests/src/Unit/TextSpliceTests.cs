namespace Markwardt.AutoRemote.Tests.Unit;

public sealed class TextSpliceTests
{
    [Theory]
    [InlineData(0, 0, "A", 6, 5, "there", "Ahello there")]
    [InlineData(6, 5, "there", 0, 0, "A ", "A hello there")]
    [InlineData(0, 5, "Hi", 6, 5, "you", "Hi you")]
    [InlineData(2, 5, "XX", 4, 5, "YY", "heXXYYld")]
    [InlineData(4, 5, "YY", 2, 5, "XX", "heXXYYld")]
    public void After_RestatesAnEditToFollowAnotherMadeToTheSameText(int start, int length, string text, int firstStart, int firstLength, string firstText, string expected)
    {
        string original = "hello world";
        TextSplice edit = new() { Start = start, Length = length, Text = text };
        TextSplice first = new() { Start = firstStart, Length = firstLength, Text = firstText };

        TextSplice restated = edit.After(first);

        string changed = first.Apply(original);
        Assert.True(restated.Fits(changed));
        Assert.Equal(expected, restated.Apply(changed));
    }

    [Theory]
    [InlineData(-1, 0, false)]
    [InlineData(0, -1, false)]
    [InlineData(2, 2, false)]
    [InlineData(int.MaxValue, int.MaxValue, false)]
    [InlineData(3, 0, true)]
    [InlineData(0, 3, true)]
    public void Fits_TellsWhetherAnEditStaysWithinTheText(int start, int length, bool fits)
        => Assert.Equal(fits, new TextSplice { Start = start, Length = length, Text = string.Empty }.Fits("abc"));
}
