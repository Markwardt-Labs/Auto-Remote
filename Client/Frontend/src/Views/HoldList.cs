namespace Markwardt.AutoRemote.Client;

/// <summary>
/// A list whose rows are <see cref="HoldListItem" />, so each can offer a context menu without being selected for it.
/// </summary>
public sealed class HoldList : ListBox
{
    /// <inheritdoc />
    protected override Type StyleKeyOverride => typeof(ListBox);

    /// <inheritdoc />
    protected override Control CreateContainerForItemOverride(object? item, int index, object? recycleKey) => new HoldListItem();

    /// <inheritdoc />
    protected override bool NeedsContainerOverride(object? item, int index, out object? recycleKey) => NeedsContainer<HoldListItem>(item, out recycleKey);
}
