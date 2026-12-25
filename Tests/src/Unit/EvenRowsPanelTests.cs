namespace Markwardt.AutoRemote.Tests.Unit;

[Collection("Headless")]
public sealed class EvenRowsPanelTests(HeadlessFixture fixture)
{
    [Theory]
    [InlineData(300, 3, 2)]
    [InlineData(500, 3, 1)]
    [InlineData(300, 2, 1)]
    [InlineData(100, 3, 3)]
    public async Task PartsShareARowWhileEachIsWideEnoughAndWrapOtherwise(int width, int parts, int rows)
    {
        (int rowCount, bool equal, bool inside) = await fixture.Run(() =>
        {
            EvenRowsPanel panel = new() { MinItemWidth = 130, Spacing = 8 };
            Border[] items = [.. Enumerable.Range(0, parts).Select(_ => new Border { Height = 20 })];
            panel.Children.AddRange(items);
            panel.Children.Add(new Border { Height = 20, IsVisible = false });
            panel.Measure(new Avalonia.Size(width, double.PositiveInfinity));
            panel.Arrange(new Avalonia.Rect(panel.DesiredSize));
            IGrouping<double, Border>[] found = [.. items.GroupBy(item => item.Bounds.Y)];
            return (found.Length, found.All(row => row.Select(item => item.Bounds.Width).Distinct().Count() == 1), items.All(item => item.Bounds.Right <= width + 0.5));
        });

        Assert.Equal((rows, true, true), (rowCount, equal, inside));
    }
}
