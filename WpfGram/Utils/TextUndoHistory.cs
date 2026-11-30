using System;
using System.Collections.Generic;

namespace WpfGram.Utils;

/// <summary>A plain-text state of an editor: the text and where the caret is in it.</summary>
public readonly record struct TextSnapshot(string Text, int Caret);

/// <summary>
/// Undo/redo for a plain-text editor, kept as snapshots of the whole text. Consecutive edits of the same kind
/// (typing, or deleting) made in quick succession form one step, like in a TextBox; a space or a new line
/// typed ends a step, so undo removes a word at a time.
/// </summary>
public sealed class TextUndoHistory
{
    /// <summary>Edits closer together than this belong to the same step.</summary>
    public const long MergeWindowMs = 1000;

    private readonly int _limit;
    private readonly List<TextSnapshot> _undo = new();
    private readonly Stack<TextSnapshot> _redo = new();
    private int _lastKind;       // +1 typing, -1 deleting, 0 nothing to merge with
    private long _lastAt;

    public TextUndoHistory(int limit = 100)
    {
        if (limit < 1)
            throw new ArgumentOutOfRangeException(nameof(limit));
        _limit = limit;
    }

    public TextSnapshot Current { get; private set; } = new(string.Empty, 0);

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    /// <summary>Forgets every step: the text was replaced from outside (sent, a draft or an edit loaded).</summary>
    public void Reset(string text, int caret)
    {
        _undo.Clear();
        _redo.Clear();
        _lastKind = 0;
        Current = new TextSnapshot(text, caret);
    }

    /// <summary>Records the text after an edit by the user, made at <paramref name="nowMs"/>.</summary>
    public void Record(string text, int caret, long nowMs)
    {
        if (text == Current.Text)
        {
            Current = Current with { Caret = caret };
            return;
        }

        int kind = text.Length >= Current.Text.Length ? 1 : -1;
        bool merge = _undo.Count > 0
            && kind == _lastKind
            && nowMs - _lastAt < MergeWindowMs
            && !(kind > 0 && AfterWord(Current));

        if (!merge)
        {
            _undo.Add(Current);
            if (_undo.Count > _limit)
                _undo.RemoveAt(0);
        }

        _redo.Clear();
        Current = new TextSnapshot(text, caret);
        _lastKind = kind;
        _lastAt = nowMs;
    }

    /// <summary>The state to go back to, or null if there is none.</summary>
    public TextSnapshot? Undo()
    {
        if (_undo.Count == 0)
            return null;
        _redo.Push(Current);
        Current = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _lastKind = 0;
        return Current;
    }

    /// <summary>The state an undo left, or null if there is none.</summary>
    public TextSnapshot? Redo()
    {
        if (_redo.Count == 0)
            return null;
        _undo.Add(Current);
        Current = _redo.Pop();
        _lastKind = 0;
        return Current;
    }

    // The last edit typed a space or a new line (it is just before the caret): the next word is a new step.
    private static bool AfterWord(TextSnapshot state) =>
        state.Caret > 0 && state.Caret <= state.Text.Length && char.IsWhiteSpace(state.Text[state.Caret - 1]);
}
