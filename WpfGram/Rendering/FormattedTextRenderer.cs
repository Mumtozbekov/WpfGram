using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

using WpfGram.Utils;

using EmojiRendering;

using TdApi = Telegram.Td.Api;

namespace WpfGram.Rendering;

/// <summary>Parameter of <see cref="FormattedTextRenderOptions.MentionCommand"/>: a @username or a user id.</summary>
public sealed record MentionTarget(string? Username, long? UserId);

public sealed class FormattedTextRenderOptions
{
    public static readonly FormattedTextRenderOptions Default = new();

    /// <summary>Executed with a <see cref="MentionTarget"/> when a mention is clicked. Without it mentions are only coloured.</summary>
    public ICommand? MentionCommand { get; init; }

    /// <summary>Executed with the hashtag text ("#tag" or "$TAG") when one is clicked. Without it hashtags are only coloured.</summary>
    public ICommand? HashtagCommand { get; init; }
}

/// <summary>
/// Turns a TDLib <see cref="TdApi.FormattedText"/> into WPF inlines for a TextBlock.
/// Inline formatting (bold, links, spoilers, ...) is applied per segment from <see cref="TextSegmenter"/>;
/// Pre/PreCode and BlockQuote become blocks hosted in an <see cref="InlineUIContainer"/>.
/// Inlines cannot be shared between TextBlocks, so call <see cref="Render"/> for each one.
/// </summary>
public static class FormattedTextRenderer
{
    // Theme tokens (Themes/Colors.*.xaml), as resource references so they follow a theme switch.
    private const string AccentBrushKey = "WgAccentText";
    private const string CodeTextKey = "WgCodeText";
    private const string SpoilerKey = "WgTextMuted";

    // Themes/Typography.xaml: Cascadia Mono / Consolas, 12.5 px (scaled with the text size setting).
    private const string MonospaceKey = "WgFontFamilyMono";
    private const string CodeFontSizeKey = "WgFontSizeSecondary";

    public static IReadOnlyList<Inline> Render(TdApi.FormattedText? formattedText, FormattedTextRenderOptions? options = null)
    {
        string? text = formattedText?.Text;
        if (string.IsNullOrEmpty(text))
            return Array.Empty<Inline>();

        var spans = (formattedText!.Entities ?? Array.Empty<TdApi.TextEntity>())
            .Select(e => new TextSpan<TdApi.TextEntity>(e.Offset, e.Length, e));
        var segments = TextSegmenter.Split(text, spans);

        var context = new RenderContext(text, options ?? FormattedTextRenderOptions.Default);
        return RenderSegments(segments, context, new HashSet<TdApi.TextEntity>());
    }

    private static List<Inline> RenderSegments(
        IReadOnlyList<TextSegment<TdApi.TextEntity>> segments,
        RenderContext context,
        HashSet<TdApi.TextEntity> renderedBlocks)
    {
        var inlines = new List<Inline>();
        int i = 0;
        while (i < segments.Count)
        {
            var block = segments[i].Tags.FirstOrDefault(t => IsBlock(t.Type) && !renderedBlocks.Contains(t));
            if (block == null)
            {
                inlines.Add(RenderInline(segments[i], context));
                i++;
                continue;
            }

            // All consecutive segments covered by this block entity form one block.
            int end = i;
            while (end < segments.Count && segments[end].Tags.Contains(block))
                end++;

            var blockSegments = segments.Skip(i).Take(end - i).ToList();
            renderedBlocks.Add(block);
            inlines.Add(RenderBlock(block, blockSegments, context, renderedBlocks));
            renderedBlocks.Remove(block);
            i = end;
        }
        return inlines;
    }

    private static bool IsBlock(TdApi.TextEntityType type) =>
        type is TdApi.TextEntityTypePre or TdApi.TextEntityTypePreCode or TdApi.TextEntityTypeBlockQuote;

    private static Inline RenderBlock(
        TdApi.TextEntity block,
        List<TextSegment<TdApi.TextEntity>> segments,
        RenderContext context,
        HashSet<TdApi.TextEntity> renderedBlocks)
    {
        // An EmojiTextBlock of its own, so emoji inside quotes and code blocks are drawn as images too.
        var content = new EmojiTextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            InlinesSource = RenderSegments(segments, context, renderedBlocks),
        };

        Border border;
        if (block.Type is TdApi.TextEntityTypeBlockQuote)
        {
            border = new Border
            {
                BorderThickness = new Thickness(3, 0, 0, 0),
                Padding = new Thickness(8, 2, 8, 2),
                Margin = new Thickness(0, 2, 0, 2),
                Child = content,
            };
            border.SetResourceReference(Border.BorderBrushProperty, AccentBrushKey);
        }
        else
        {
            content.SetResourceReference(TextElement.FontFamilyProperty, MonospaceKey);
            content.SetResourceReference(TextElement.FontSizeProperty, CodeFontSizeKey);
            content.SetResourceReference(TextElement.ForegroundProperty, CodeTextKey);
            content.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            content.LineHeight = 19; // 1.5 × 12.5 px
            string code = string.Concat(segments.Select(s => s.Text));

            // Copy icon button; its name is what screen readers announce, the tooltip also shows the language.
            string copyName = WpfGram.Localization.L.Tr("Code_Copy");
            var copy = new Button
            {
                Content = new Wpf.Ui.Controls.SymbolIcon { Symbol = Wpf.Ui.Controls.SymbolRegular.Copy20, FontSize = 16 },
                Width = 28,
                Height = 28,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                ToolTip = block.Type is TdApi.TextEntityTypePreCode { Language.Length: > 0 } pre ? $"{copyName} ({pre.Language})" : copyName,
            };
            copy.SetResourceReference(FrameworkElement.StyleProperty, "WgIconButton");
            System.Windows.Automation.AutomationProperties.SetName(copy, copyName);
            copy.Click += (_, _) => CopyToClipboard(code);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(content);
            Grid.SetColumn(copy, 1);
            copy.Margin = new Thickness(8, 0, 0, 0);
            grid.Children.Add(copy);

            border = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 10, 8, 10),
                Margin = new Thickness(0, 2, 0, 2),
                Child = grid,
            };
            // WgCodeBg, or WgBubbleOutInner in an outgoing bubble (inherited from the bubble).
            BubbleTheme.BindInnerBackground(border, Border.BackgroundProperty);
        }

        return new InlineUIContainer(border) { BaselineAlignment = BaselineAlignment.Top };
    }

    private static Inline RenderInline(TextSegment<TdApi.TextEntity> segment, RenderContext context)
    {
        var spoiler = segment.Tags.LastOrDefault(t => t.Type is TdApi.TextEntityTypeSpoiler);
        if (spoiler == null)
            return RenderFormatted(segment, context);

        // While hidden, the spoiler holds only a plain placeholder Run: links, hashtags and other
        // coloured parts would otherwise stay visible through the transparent foreground. The real,
        // formatted content is created when the spoiler is revealed.
        var span = new Span(new Run(segment.Text));
        context.Spoiler(spoiler).Hide(span, () => RenderFormatted(segment, context));
        return span;
    }

    private static Inline RenderFormatted(TextSegment<TdApi.TextEntity> segment, RenderContext context)
    {
        var run = new Run(segment.Text);
        TextDecorationCollection? decorations = null;
        TdApi.TextEntity? link = null;

        foreach (var entity in segment.Tags)
        {
            switch (entity.Type)
            {
                case TdApi.TextEntityTypeBold:
                    run.FontWeight = FontWeights.Bold;
                    break;
                case TdApi.TextEntityTypeItalic:
                    run.FontStyle = FontStyles.Italic;
                    break;
                case TdApi.TextEntityTypeUnderline:
                    (decorations ??= new TextDecorationCollection()).Add(TextDecorations.Underline);
                    break;
                case TdApi.TextEntityTypeStrikethrough:
                    (decorations ??= new TextDecorationCollection()).Add(TextDecorations.Strikethrough);
                    break;
                case TdApi.TextEntityTypeCode:
                    run.SetResourceReference(TextElement.FontFamilyProperty, MonospaceKey);
                    run.SetResourceReference(TextElement.FontSizeProperty, CodeFontSizeKey);
                    BubbleTheme.BindInnerBackground(run, TextElement.BackgroundProperty);
                    run.SetResourceReference(TextElement.ForegroundProperty, CodeTextKey);
                    break;
                case TdApi.TextEntityTypeHashtag:
                case TdApi.TextEntityTypeCashtag:
                    if (context.Options.HashtagCommand != null)
                        link = entity; // clickable: searches the chat
                    else
                        run.SetResourceReference(TextElement.ForegroundProperty, AccentBrushKey);
                    break;
                case TdApi.TextEntityTypeBotCommand:
                    run.SetResourceReference(TextElement.ForegroundProperty, AccentBrushKey);
                    break;
                case TdApi.TextEntityTypeUrl:
                case TdApi.TextEntityTypeTextUrl:
                case TdApi.TextEntityTypeEmailAddress:
                case TdApi.TextEntityTypePhoneNumber:
                case TdApi.TextEntityTypeMention:
                case TdApi.TextEntityTypeMentionName:
                    link = entity; // innermost link wins
                    break;
                // Spoiler: handled by RenderInline.
                // CustomEmoji: the entity text is the fallback emoji, rendered as plain text for now.
                // BankCardNumber, MediaTimestamp: plain text.
            }
        }

        if (decorations != null)
            run.TextDecorations = decorations;

        return link != null ? WrapInLink(run, link, segment, context) : run;
    }

    private static Inline WrapInLink(Run run, TdApi.TextEntity entity, TextSegment<TdApi.TextEntity> segment, RenderContext context)
    {
        string entityText = context.EntityText(entity);

        switch (entity.Type)
        {
            case TdApi.TextEntityTypeMention:
            case TdApi.TextEntityTypeMentionName:
            {
                var command = context.Options.MentionCommand;
                if (command == null)
                {
                    run.SetResourceReference(TextElement.ForegroundProperty, AccentBrushKey);
                    return run;
                }
                var target = entity.Type is TdApi.TextEntityTypeMentionName byId
                    ? new MentionTarget(null, byId.UserId)
                    : new MentionTarget(entityText.TrimStart('@'), null);
                return new Hyperlink(run) { Command = command, CommandParameter = target };
            }

            case TdApi.TextEntityTypeHashtag:
            case TdApi.TextEntityTypeCashtag:
                return new Hyperlink(run) { Command = context.Options.HashtagCommand, CommandParameter = entityText };

            default:
            {
                string? raw = entity.Type switch
                {
                    TdApi.TextEntityTypeTextUrl textUrl => textUrl.Url,
                    TdApi.TextEntityTypeEmailAddress => LinkPolicy.ForEmail(entityText),
                    TdApi.TextEntityTypePhoneNumber => LinkPolicy.ForPhone(entityText),
                    _ => entityText,
                };
                bool isBareUrl = entity.Type is TdApi.TextEntityTypeUrl;
                if (!LinkPolicy.TryGetSafeUri(raw, isBareUrl, out var uri))
                    return run; // not openable: keep as text

                var hyperlink = new Hyperlink(run) { ToolTip = uri.OriginalString };
                hyperlink.Click += (_, _) => OpenUri(uri);
                return hyperlink;
            }
        }
    }

    private static void OpenUri(Uri uri)
    {
        // Re-check at click time; the policy is the only gate before the shell sees the string.
        if (!LinkPolicy.TryGetSafeUri(uri.OriginalString, addHttpsIfMissing: false, out var safe))
            return;
        try
        {
            Process.Start(new ProcessStartInfo(safe.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[FormattedTextRenderer] Could not open {safe}: {ex}");
        }
    }

    private static void CopyToClipboard(string text)
    {
        try
        {
            Clipboard.SetText(text);
        }
        catch (Exception ex)
        {
            // The clipboard can be locked by another process.
            Debug.WriteLine($"[FormattedTextRenderer] Copy failed: {ex}");
        }
    }

    /// <summary>State for one Render call: options, entity texts and spoiler groups.</summary>
    private sealed class RenderContext
    {
        private readonly Dictionary<TdApi.TextEntity, SpoilerGroup> _spoilers = new();

        private readonly string _text;

        public RenderContext(string text, FormattedTextRenderOptions options)
        {
            _text = text;
            Options = options;
        }

        public FormattedTextRenderOptions Options { get; }

        public SpoilerGroup Spoiler(TdApi.TextEntity entity)
        {
            if (!_spoilers.TryGetValue(entity, out var group))
                _spoilers[entity] = group = new SpoilerGroup();
            return group;
        }

        /// <summary>
        /// Text of the whole entity, not just this segment: a link split into several segments
        /// (e.g. half of it bold) must still open the full URL.
        /// </summary>
        public string EntityText(TdApi.TextEntity entity)
        {
            int start = Math.Clamp(entity.Offset, 0, _text.Length);
            int end = Math.Clamp(entity.Offset + entity.Length, start, _text.Length);
            return _text.Substring(start, end - start);
        }
    }

    /// <summary>All pieces of one spoiler entity: hidden together, revealed together on click.</summary>
    private sealed class SpoilerGroup
    {
        private readonly List<(Span Span, Func<Inline> CreateContent)> _parts = new();
        private bool _revealed;

        /// <param name="span">Holds a plain placeholder while hidden.</param>
        /// <param name="createContent">Builds the real, formatted content on reveal.</param>
        public void Hide(Span span, Func<Inline> createContent)
        {
            _parts.Add((span, createContent));
            span.SetResourceReference(TextElement.BackgroundProperty, SpoilerKey);
            span.Foreground = Brushes.Transparent;
            EmojiTextBlock.SetIsEmojiHidden(span, true);
            span.Cursor = Cursors.Hand;
            span.MouseLeftButtonDown += OnClick;
        }

        private void OnClick(object sender, MouseButtonEventArgs e)
        {
            if (_revealed)
                return;
            _revealed = true;
            e.Handled = true;

            var owners = new HashSet<EmojiTextBlock>();
            foreach (var (span, createContent) in _parts)
            {
                span.MouseLeftButtonDown -= OnClick;
                span.Inlines.Clear();
                span.Inlines.Add(createContent());
                span.ClearValue(TextElement.BackgroundProperty);
                span.ClearValue(TextElement.ForegroundProperty);
                span.ClearValue(EmojiTextBlock.IsEmojiHiddenProperty);
                span.ClearValue(FrameworkContentElement.CursorProperty);

                if (FindOwner(span) is { } owner)
                    owners.Add(owner);
            }

            // The new Runs were added after the TextBlock processed its content: draw their emoji too.
            foreach (var owner in owners)
                owner.RefreshEmoji();
        }

        private static EmojiTextBlock? FindOwner(TextElement element)
        {
            DependencyObject? current = element;
            while (current is TextElement textElement)
                current = textElement.Parent;
            return current as EmojiTextBlock;
        }
    }
}
