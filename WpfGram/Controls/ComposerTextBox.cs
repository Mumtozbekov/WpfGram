using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

using EmojiRendering;

using WpfGram.Utils;

namespace WpfGram.Controls;

/// <summary>
/// The message input: plain text like a TextBox, but emoji are shown as colour images from the bundled font,
/// as in the messages (WPF draws colour fonts in one colour, so a TextBox cannot).
/// </summary>
/// <remarks>
/// <para>The document is one Paragraph of Runs, LineBreaks (Shift+Enter) and an InlineUIContainer per emoji;
/// <see cref="Text"/> is its plain text, with "\n" for a new line. Emoji typed, pasted or put in by the
/// Windows emoji panel land in a Run and are replaced by images right after the change.</para>
/// <para>Only plain text goes in and out: a paste takes the clipboard's text, a copy puts the text with its
/// emoji, and the formatting shortcuts of a RichTextBox (Ctrl+B, Ctrl+E, ...) do nothing.</para>
/// <para>WPF's own undo would also undo the emoji replacement, which would then happen again at once, so
/// undo/redo is done here on the plain text (<see cref="TextUndoHistory"/>).</para>
/// </remarks>
public class ComposerTextBox : RichTextBox
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(ComposerTextBox),
        new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnTextPropertyChanged)
        {
            DefaultUpdateSourceTrigger = System.Windows.Data.UpdateSourceTrigger.PropertyChanged,
        });

    /// <summary>The plain text; "\n" separates lines.</summary>
    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    private readonly TextUndoHistory _history = new();
    private bool _changingDocument;   // the document is rebuilt or its emoji replaced: not a user edit
    private bool _publishingText;     // Text is being set from the document
    private bool _replacePending;

    public ComposerTextBox()
    {
        IsUndoEnabled = false;
        AcceptsReturn = true;
        AcceptsTab = false;
        Document = NewDocument();
        // A paste of several lines splits the Paragraph: the new ones get no margin either.
        Resources.Add(typeof(Paragraph), new Style(typeof(Paragraph)) { Setters = { new Setter(Block.MarginProperty, new Thickness(0)) } });

        DataObject.AddPastingHandler(this, OnPasting);
        DataObject.AddCopyingHandler(this, OnCopying);
        TextChanged += OnDocumentChanged;
    }

    #region Public operations

    /// <summary>Puts <paramref name="text"/> at the caret, replacing the selection; the caret ends up after it.</summary>
    public void InsertText(string text)
    {
        var (start, end) = SelectionOffsets();
        string current = Text ?? string.Empty;
        string next = current[..start] + Normalize(text) + current[end..];
        ApplyUserEdit(next, start + Normalize(text).Length);
    }

    public void MoveCaretToEnd() => CaretPosition = Document.ContentEnd.GetInsertionPosition(LogicalDirection.Backward);

    #endregion

    #region Text <-> document

    private static void OnTextPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var box = (ComposerTextBox)d;
        if (box._publishingText)
            return;

        string text = Normalize((string?)e.NewValue);
        if (text == box.GetDocumentText())
            return;

        // Set from outside (sent, a draft or a message to edit): a new start for undo.
        box.SetDocument(text);
        box.MoveCaretToEnd();
        box._history.Reset(text, text.Length);
    }

    private void OnDocumentChanged(object sender, TextChangedEventArgs e)
    {
        if (_changingDocument)
            return;

        string text = GetDocumentText();
        PublishText(text);
        _history.Record(text, OffsetOf(CaretPosition), Environment.TickCount64);

        // Emoji typed or pasted are in a Run now. Replace them after this change is complete (changing the
        // document from inside its own change notification breaks IME input), before the next render.
        if (!_replacePending && HasEmojiInRuns())
        {
            _replacePending = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Normal, ReplaceEmojiInRuns);
        }
    }

    private void PublishText(string text)
    {
        _publishingText = true;
        try { SetCurrentValue(TextProperty, text); }
        finally { _publishingText = false; }
    }

    private void ApplyUserEdit(string text, int caret)
    {
        SetDocument(text);
        CaretPosition = PointerAt(caret);
        PublishText(text);
        _history.Record(text, caret, Environment.TickCount64);
    }

    private void Restore(TextSnapshot? state)
    {
        if (state is not { } s)
            return;
        SetDocument(s.Text);
        CaretPosition = PointerAt(s.Caret);
        PublishText(s.Text);
    }

    private static string Normalize(string? text) =>
        string.IsNullOrEmpty(text) ? string.Empty : text.Replace("\r\n", "\n").Replace('\r', '\n');

    private FlowDocument NewDocument() => new() { PagePadding = new Thickness(0) };

    /// <summary>Replaces the whole document with <paramref name="text"/>: Runs, LineBreaks and emoji images.</summary>
    private void SetDocument(string text)
    {
        _changingDocument = true;
        try
        {
            var paragraph = new Paragraph { Margin = new Thickness(0) };
            string[] lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (i > 0)
                    paragraph.Inlines.Add(new LineBreak());
                AddWithEmoji(paragraph.Inlines, lines[i], before: null);
            }

            Document.Blocks.Clear();
            Document.Blocks.Add(paragraph);
        }
        finally
        {
            _changingDocument = false;
        }
    }

    /// <summary>The plain text of the document.</summary>
    private string GetDocumentText()
    {
        var text = new StringBuilder();
        foreach (var piece in Pieces())
            text.Append(piece.Text);
        return text.ToString();
    }

    /// <summary>
    /// The document as a sequence of pieces of plain text, in order: a Run's text, "\n" for a LineBreak or
    /// between paragraphs, an emoji for its image. An image or a new line is one piece the caret cannot be in.
    /// </summary>
    private IEnumerable<Piece> Pieces()
    {
        Paragraph? previous = null;
        foreach (var block in Document.Blocks)
        {
            if (block is not Paragraph paragraph)
                continue; // only paragraphs are ever created; a paste is reduced to plain text
            if (previous != null)
                yield return new Piece(previous.ContentEnd, paragraph.ContentStart, "\n", Atomic: true);
            foreach (var piece in Pieces(paragraph.Inlines))
                yield return piece;
            previous = paragraph;
        }
    }

    private static IEnumerable<Piece> Pieces(InlineCollection inlines)
    {
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case Run run:
                    yield return new Piece(run.ContentStart, run.ContentEnd, run.Text, Atomic: false);
                    break;
                case LineBreak lineBreak:
                    yield return new Piece(lineBreak.ElementStart, lineBreak.ElementEnd, "\n", Atomic: true);
                    break;
                case InlineUIContainer { Tag: EmojiMark mark } container:
                    yield return new Piece(container.ElementStart, container.ElementEnd, mark.Emoji, Atomic: true);
                    break;
                case Span span:
                    foreach (var piece in Pieces(span.Inlines))
                        yield return piece;
                    break;
            }
        }
    }

    private readonly record struct Piece(TextPointer Start, TextPointer End, string Text, bool Atomic);

    /// <summary>How many characters of <see cref="Text"/> are before <paramref name="position"/>.</summary>
    private int OffsetOf(TextPointer position)
    {
        int offset = 0;
        foreach (var piece in Pieces())
        {
            if (position.CompareTo(piece.End) >= 0)
            {
                offset += piece.Text.Length;
                continue;
            }
            if (!piece.Atomic && position.CompareTo(piece.Start) > 0)
                offset += piece.Start.GetOffsetToPosition(position);
            break;
        }
        return offset;
    }

    /// <summary>The position after <paramref name="offset"/> characters of <see cref="Text"/>.</summary>
    private TextPointer PointerAt(int offset)
    {
        int remaining = Math.Max(0, offset);
        foreach (var piece in Pieces())
        {
            int length = piece.Text.Length;
            if (!piece.Atomic && remaining <= length)
                return Insertion(piece.Start.GetPositionAtOffset(remaining) ?? piece.End);
            if (piece.Atomic && remaining == 0)
                return Insertion(piece.Start);
            if (piece.Atomic && remaining < length)
                return Insertion(piece.End); // inside an emoji: after it
            remaining -= length;
        }
        return Insertion(Document.ContentEnd);
    }

    private static TextPointer Insertion(TextPointer position) =>
        position.IsAtInsertionPosition ? position : position.GetInsertionPosition(LogicalDirection.Backward);

    private (int Start, int End) SelectionOffsets()
    {
        int start = OffsetOf(Selection.Start);
        int end = OffsetOf(Selection.End);
        return start <= end ? (start, end) : (end, start);
    }

    #endregion

    #region Emoji images

    private sealed record EmojiMark(string Emoji);

    private bool HasEmojiInRuns() =>
        Pieces().Any(p => !p.Atomic && p.Text.Length > 0 && EmojiTextParser.ParseText(p.Text).Any(s => s.IsEmoji));

    /// <summary>Replaces the emoji in Runs by images, keeping the caret and the selection where they were.</summary>
    private void ReplaceEmojiInRuns()
    {
        _replacePending = false;
        var runs = Pieces().Where(p => !p.Atomic).Select(p => p.Start.Parent).OfType<Run>().ToList();
        if (runs.Count == 0)
            return;

        var (start, end) = SelectionOffsets();
        bool changed = false;
        _changingDocument = true;
        BeginChange();
        try
        {
            foreach (var run in runs)
            {
                var segments = EmojiTextParser.ParseText(run.Text);
                if (!segments.Any(s => s.IsEmoji))
                    continue;
                AddWithEmoji(run.SiblingInlines, run.Text, before: run);
                run.SiblingInlines.Remove(run);
                changed = true;
            }
        }
        finally
        {
            EndChange();
            _changingDocument = false;
        }

        if (changed)
            Selection.Select(PointerAt(start), PointerAt(end));
    }

    /// <summary>
    /// Adds <paramref name="text"/> as Runs and emoji images: at the end of <paramref name="inlines"/>, or before
    /// <paramref name="before"/>. An emoji the font has no picture for stays text.
    /// </summary>
    private void AddWithEmoji(InlineCollection inlines, string text, Inline? before)
    {
        void Add(Inline inline)
        {
            if (before != null)
                inlines.InsertBefore(before, inline);
            else
                inlines.Add(inline);
        }

        var plain = new StringBuilder();
        void Flush()
        {
            if (plain.Length > 0)
                Add(new Run(plain.ToString()));
            plain.Clear();
        }

        foreach (var segment in EmojiTextParser.ParseText(text))
        {
            var image = segment.IsEmoji ? CreateEmojiImage(segment.Content) : null;
            if (image == null)
            {
                plain.Append(segment.Content);
                continue;
            }
            Flush();
            Add(new InlineUIContainer(image)
            {
                BaselineAlignment = BaselineAlignment.Center,
                Tag = new EmojiMark(segment.Content),
            });
        }
        Flush();
    }

    private Image? CreateEmojiImage(string emoji)
    {
        var source = EmojiBitmaps.Render(emoji, FontSize);
        if (source == null)
            return null;
        var image = new Image
        {
            Source = source,
            Width = FontSize + 2,
            Height = FontSize + 2,
            Stretch = Stretch.Uniform,
            // A click on an emoji puts the caret next to it, as on a letter.
            IsHitTestVisible = false,
        };
        return image;
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property != FontSizeProperty || Document == null)
            return;

        // The images were rendered for the old size.
        foreach (var piece in Pieces().Where(p => p.Atomic).ToList())
        {
            if (piece.Start.GetAdjacentElement(LogicalDirection.Forward) is InlineUIContainer { Tag: EmojiMark mark, Child: Image image })
            {
                image.Source = EmojiBitmaps.Render(mark.Emoji, FontSize);
                image.Width = image.Height = FontSize + 2;
            }
        }
    }

    /// <summary>
    /// Emoji pictures drawn by EmojiTextBlock, which owns the font and its cache: one hidden instance, reused,
    /// is asked for each emoji.
    /// </summary>
    private static class EmojiBitmaps
    {
        private static EmojiTextBlock? _renderer;

        public static ImageSource? Render(string emoji, double fontSize)
        {
            _renderer ??= new EmojiTextBlock();
            _renderer.Text = string.Empty;
            _renderer.FontSize = fontSize;
            _renderer.Text = emoji;
            return _renderer.Inlines.FirstInline is InlineUIContainer { Child: Image { Source: BitmapSource source } } ? source : null;
        }
    }

    #endregion

    #region Clipboard, keys

    // Only text comes in: no formatting, pictures or tables from a rich paste or a drop.
    private void OnPasting(object sender, DataObjectPastingEventArgs e)
    {
        if (e.SourceDataObject.GetData(DataFormats.UnicodeText, true) is not string text || text.Length == 0)
        {
            e.CancelCommand();
            return;
        }

        e.DataObject = new DataObject(DataFormats.UnicodeText, text);
        e.FormatToApply = DataFormats.UnicodeText;
    }

    // The text of a selection skips the images: put the emoji back in.
    private void OnCopying(object sender, DataObjectCopyingEventArgs e)
    {
        var (start, end) = SelectionOffsets();
        string text = (Text ?? string.Empty)[start..end].Replace("\n", Environment.NewLine);
        e.DataObject.SetData(DataFormats.UnicodeText, text);
        e.DataObject.SetData(DataFormats.Text, text);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        var modifiers = Keyboard.Modifiers;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (modifiers.HasFlag(ModifierKeys.Control) && !modifiers.HasFlag(ModifierKeys.Alt))
        {
            bool shift = modifiers.HasFlag(ModifierKeys.Shift);
            if (key == Key.Z && !shift) { e.Handled = true; Restore(_history.Undo()); return; }
            if (key == Key.Y || (key == Key.Z && shift)) { e.Handled = true; Restore(_history.Redo()); return; }
            if (IsFormattingKey(key)) { e.Handled = true; return; }
        }

        base.OnPreviewKeyDown(e);
    }

    // RichTextBox shortcuts: bold, italic, underline (B I U), alignment (E L R J), indent (T), lists (Shift+L,
    // Shift+N), sub/superscript (=), font size ([ ]), reset formatting (Space).
    private static bool IsFormattingKey(Key key) => key is
        Key.B or Key.I or Key.U or Key.E or Key.L or Key.R or Key.J or Key.T or Key.N or
        Key.OemPlus or Key.OemOpenBrackets or Key.OemCloseBrackets or Key.Space;

    #endregion
}
