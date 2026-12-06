namespace Markwardt.AutoRemote.Tests.Unit;

[Collection("Headless")]
public sealed class ChunkedUndoTests(HeadlessFixture fixture)
{
    private sealed class ManualTime : TimeProvider
    {
        private DateTimeOffset now = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => now;

        public void Advance(TimeSpan span) => now += span;
    }

    private async Task<T> Edit<T>(Func<Window, TextBox, ManualTime, ChunkedUndo, T> script) => await fixture.Run(() =>
    {
        ManualTime time = new();
        TextBox box = new() { AcceptsReturn = true };
        Window window = new() { Content = box };
        window.Show();
        box.Focus();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        ChunkedUndo undo = new(box, time);

        try
        {
            return script(window, box, time, undo);
        }
        finally
        {
            window.Close();
        }
    });

    private void Type(Window window, ManualTime time, string text)
    {
        foreach (char letter in text)
        {
            window.KeyTextInput(letter.ToString());
            time.Advance(TimeSpan.FromMilliseconds(100));
        }
    }

    [Fact]
    public async Task Undo_TakesBackAWholeRunOfTypingAtOnceAndRedoBringsItBack()
    {
        (string[] steps, string redone) = await Edit((window, box, time, undo) =>
        {
            Type(window, time, "hello big world");
            time.Advance(TimeSpan.FromSeconds(3));
            Type(window, time, " and more");
            List<string> texts = [box.Text!];

            while (undo.Undo())
            {
                texts.Add(box.Text!);
            }

            undo.Redo();
            return (texts.ToArray(), box.Text!);
        });

        Assert.Equal(["hello big world and more", "hello big world", string.Empty], steps);
        Assert.Equal("hello big world", redone);
    }

    [Fact]
    public async Task Undo_StartsANewChunkAfterAPauseANewLineAndWhenTypingTurnsToDeleting()
    {
        string[] steps = await Edit((window, box, time, undo) =>
        {
            Type(window, time, "one two");
            window.KeyPress(Avalonia.Input.Key.Enter, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Enter, null);
            Type(window, time, "three");
            window.KeyPress(Avalonia.Input.Key.Back, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Backspace, null);
            window.KeyPress(Avalonia.Input.Key.Back, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Backspace, null);
            List<string> texts = [box.Text!];

            while (undo.Undo())
            {
                texts.Add(box.Text!);
            }

            return texts.ToArray();
        });

        Assert.Equal(["one two\nthr", "one two\nthree", "one two", string.Empty], steps.Select(step => step.Replace("\r", string.Empty)));
    }

    [Fact]
    public async Task Undo_KeepsFarMoreStepsThanTheTextBoxDoesAndRedoIsClearedByNewTyping()
    {
        (int undone, string text) = await Edit((window, box, time, undo) =>
        {
            for (int word = 0; word < 60; word++)
            {
                Type(window, time, "x");
                time.Advance(TimeSpan.FromSeconds(3));
            }

            int steps = 0;

            while (undo.Undo())
            {
                steps++;
            }

            undo.Redo();
            Type(window, time, "y");
            return (steps, box.Text! + undo.Redo());
        });

        Assert.Equal(60, undone);
        Assert.Equal("xy" + false, text);
    }

    [Fact]
    public async Task Undo_TakesAPastedTextBackAsOneStepAndPutsTheCaretWhereItWas()
    {
        (string text, int caret) = await Edit((window, box, time, undo) =>
        {
            Type(window, time, "ab");
            time.Advance(TimeSpan.FromSeconds(3));
            box.Text = "ab pasted words here";
            undo.Undo();
            return (box.Text!, box.CaretIndex);
        });

        Assert.Equal(("ab", 2), (text, caret));
    }

    [Fact]
    public async Task Reset_ForgetsTheHistory()
    {
        bool undone = await Edit((window, box, time, undo) =>
        {
            Type(window, time, "typed");
            undo.Reset();
            return undo.Undo();
        });

        Assert.False(undone);
    }
}
