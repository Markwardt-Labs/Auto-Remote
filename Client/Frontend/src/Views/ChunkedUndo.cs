namespace Markwardt.AutoRemote.Client;

/// <summary>
/// Undo and redo for a text box that steps back over chunks of typing instead of single characters, and keeps a long history.
/// </summary>
internal interface IChunkedUndo
{
    /// <summary>
    /// Forgets the history, as when the box starts showing the text of something else.
    /// </summary>
    void Reset();

    /// <summary>
    /// Puts the text back to what it was before the latest chunk of editing.
    /// </summary>
    /// <returns><see langword="true" /> if there was a chunk to take back.</returns>
    bool Undo();

    /// <summary>
    /// Brings back the chunk that <see cref="Undo" /> took back last.
    /// </summary>
    /// <returns><see langword="true" /> if there was a chunk to bring back.</returns>
    bool Redo();
}

/// <inheritdoc />
internal sealed class ChunkedUndo : IChunkedUndo
{
    private enum Kind
    {
        Typed,
        Deleted,
        Replaced
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ChunkedUndo" /> class and takes over the undo of the box.
    /// </summary>
    /// <param name="box">The text box.</param>
    /// <param name="time">The clock that tells how long a pause in the editing was.</param>
    public ChunkedUndo(TextBox box, TimeProvider? time = null)
    {
        this.box = box;
        this.time = time ?? TimeProvider.System;
        text = box.Text ?? string.Empty;
        box.IsUndoEnabled = false;
        box.PropertyChanged += (_, args) =>
        {
            if (args.Property == TextBox.TextProperty)
            {
                Changed(box.Text ?? string.Empty);
            }
        };
        box.DataContextChanged += (_, _) => Reset();
    }

    private readonly TextBox box;

    private readonly TimeProvider time;

    private readonly List<string> before = [];

    private readonly List<string> after = [];

    private readonly int limit = 1000;

    private readonly TimeSpan pause = TimeSpan.FromSeconds(1.5);

    private readonly int chunkSize = 40;

    private string text;

    private DateTimeOffset last;

    private bool inChunk;

    private Kind kind;

    private int expected;

    private int length;

    private bool ignoring;

    private bool restoring;

    /// <inheritdoc />
    public void Reset()
    {
        before.Clear();
        after.Clear();
        inChunk = false;
        ignoring = true;

        // The text of the new context arrives with or just after its data context.
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            ignoring = false;
            text = box.Text ?? string.Empty;
        }, Avalonia.Threading.DispatcherPriority.Background);
    }

    /// <inheritdoc />
    public bool Undo() => Move(before, after);

    /// <inheritdoc />
    public bool Redo() => Move(after, before);

    private (int Start, int Removed, int Added) Diff(string old, string now)
    {
        int start = 0;
        int shortest = Math.Min(old.Length, now.Length);

        while (start < shortest && old[start] == now[start])
        {
            start++;
        }

        int end = 0;

        while (end < shortest - start && old[old.Length - 1 - end] == now[now.Length - 1 - end])
        {
            end++;
        }

        return (start, old.Length - start - end, now.Length - start - end);
    }

    private void Changed(string now)
    {
        if (now == text || restoring)
        {
            return;
        }

        if (ignoring || !box.IsKeyboardFocusWithin)
        {
            before.Clear();
            after.Clear();
            inChunk = false;
            text = now;
            return;
        }

        (int start, int removed, int added) = Diff(text, now);
        Kind change = removed == 0 && added is > 0 and <= 2 ? Kind.Typed : added == 0 && removed == 1 ? Kind.Deleted : Kind.Replaced;
        DateTimeOffset at = time.GetUtcNow();
        bool breaks = change == Kind.Typed && now.AsSpan(start, added).Contains('\n') || change == Kind.Typed && length >= chunkSize && char.IsWhiteSpace(now[start]);
        bool goesOn = inChunk && change != Kind.Replaced && change == kind && !breaks && at - last <= pause && Math.Abs(start - expected) <= 1;

        if (!goesOn)
        {
            before.Add(text);

            if (before.Count > limit)
            {
                before.RemoveAt(0);
            }

            after.Clear();
            length = 0;
        }

        inChunk = change != Kind.Replaced;
        kind = change;
        expected = change == Kind.Typed ? start + added : start;
        length += added + removed;
        last = at;
        text = now;
    }

    private bool Move(List<string> from, List<string> to)
    {
        if (from.Count == 0)
        {
            return false;
        }

        string target = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add(text);
        (int start, _, int added) = Diff(text, target);
        restoring = true;
        box.Text = target;
        restoring = false;
        text = target;
        box.CaretIndex = start + added;
        box.SelectionStart = box.SelectionEnd = start + added;
        inChunk = false;
        return true;
    }
}
