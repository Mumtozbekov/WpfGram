using WpfGram.Utils;

namespace WpfGram.Tests;

public class TextUndoHistoryTests
{
    // Types text one character at a time, 100 ms apart, starting at `at`.
    private static long Type(TextUndoHistory history, string text, long at)
    {
        string current = history.Current.Text;
        foreach (char c in text)
        {
            current += c;
            history.Record(current, current.Length, at);
            at += 100;
        }
        return at;
    }

    [Fact]
    public void Quick_typing_is_one_step_per_word()
    {
        var history = new TextUndoHistory();
        Type(history, "salom dunyo", 0);

        Assert.Equal(new TextSnapshot("salom ", 6), history.Undo());
        Assert.Equal(new TextSnapshot(string.Empty, 0), history.Undo());
        Assert.Null(history.Undo());
    }

    [Fact]
    public void A_pause_starts_a_new_step()
    {
        var history = new TextUndoHistory();
        long at = Type(history, "ab", 0);
        Type(history, "cd", at + TextUndoHistory.MergeWindowMs);

        Assert.Equal("ab", history.Undo()?.Text);
    }

    [Fact]
    public void Deleting_after_typing_is_a_new_step()
    {
        var history = new TextUndoHistory();
        long at = Type(history, "abc", 0);
        history.Record("ab", 2, at);
        history.Record("a", 1, at + 100);

        Assert.Equal("abc", history.Undo()?.Text);
        Assert.Equal(string.Empty, history.Undo()?.Text);
    }

    [Fact]
    public void Redo_returns_and_a_new_edit_clears_it()
    {
        var history = new TextUndoHistory();
        Type(history, "hi", 0);
        history.Undo();
        Assert.True(history.CanRedo);
        Assert.Equal(new TextSnapshot("hi", 2), history.Redo());
        Assert.Null(history.Redo());

        history.Undo();
        history.Record("x", 1, 10_000);
        Assert.False(history.CanRedo);
    }

    [Fact]
    public void An_emoji_inserted_at_once_is_its_own_step_after_a_pause()
    {
        var history = new TextUndoHistory();
        history.Record("ok", 2, 0);
        history.Record("ok😂", 4, 5_000);
        Assert.Equal("ok", history.Undo()?.Text);
    }

    [Fact]
    public void Same_text_only_moves_the_caret_and_reset_forgets_everything()
    {
        var history = new TextUndoHistory();
        Type(history, "abc", 0);
        history.Record("abc", 1, 5_000);
        Assert.Equal(1, history.Current.Caret);

        history.Reset("draft", 5);
        Assert.False(history.CanUndo);
        Assert.Equal(new TextSnapshot("draft", 5), history.Current);
    }

    [Fact]
    public void Keeps_at_most_the_limit()
    {
        var history = new TextUndoHistory(limit: 2);
        history.Record("a", 1, 0);
        history.Record("ab", 2, 5_000);
        history.Record("abc", 3, 10_000);

        Assert.Equal("ab", history.Undo()?.Text);
        Assert.Equal("a", history.Undo()?.Text);
        Assert.Null(history.Undo());
    }
}
