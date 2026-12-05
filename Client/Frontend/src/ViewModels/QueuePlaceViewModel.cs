namespace Markwardt.AutoRemote.Client;

/// <summary>
/// Where a queued input stands in the queue. It changes in place, so a row is not made anew, buttons and all, when only its neighbors change.
/// </summary>
internal sealed class QueuePlaceViewModel : ViewModelBase
{
    private bool canMoveUp;

    private bool canMoveDown;

    /// <summary>
    /// Gets or sets a value indicating whether a queued input is before this one, which it can be moved ahead of.
    /// </summary>
    public bool CanMoveUp
    {
        get => canMoveUp;
        set => Set(ref canMoveUp, value);
    }

    /// <summary>
    /// Gets or sets a value indicating whether a queued input is after this one, which it can be moved behind.
    /// </summary>
    public bool CanMoveDown
    {
        get => canMoveDown;
        set => Set(ref canMoveDown, value);
    }
}
