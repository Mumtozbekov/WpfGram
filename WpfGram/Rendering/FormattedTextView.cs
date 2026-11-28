using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;

using EmojiRendering;

using WpfGram.ViewModels;

using TdApi = Telegram.Td.Api;

namespace WpfGram.Rendering;

/// <summary>
/// Attached property that shows a TDLib FormattedText in an <see cref="EmojiTextBlock"/>, with entities
/// rendered by <see cref="FormattedTextRenderer"/> and emoji drawn by the EmojiTextBlock:
/// <code>&lt;emoji:EmojiTextBlock rendering:FormattedTextView.Text="{Binding Content.Text}" /&gt;</code>
/// </summary>
public static class FormattedTextView
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(TdApi.FormattedText), typeof(FormattedTextView), new PropertyMetadata(null, OnTextChanged));

    public static TdApi.FormattedText? GetText(DependencyObject element) => (TdApi.FormattedText?)element.GetValue(TextProperty);

    public static void SetText(DependencyObject element, TdApi.FormattedText? value) => element.SetValue(TextProperty, value);

    private static MainViewModel? _main;

    private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not EmojiTextBlock textBlock)
            return;

        var main = GetMain();
        var options = new FormattedTextRenderOptions
        {
            MentionCommand = main?.OpenMentionCommand,
            HashtagCommand = main?.SearchHashtagCommand,
        };
        // A fresh set of inlines every time: inlines cannot be shared between TextBlocks.
        textBlock.InlinesSource = FormattedTextRenderer.Render(e.NewValue as TdApi.FormattedText, options);
    }

    private static MainViewModel? GetMain()
    {
        if (_main != null)
            return _main;
        try
        {
            _main = App.GetRequiredService<MainViewModel>();
        }
        catch (Exception ex) when (ex is InvalidOperationException || ex is NullReferenceException)
        {
            // Designer, or before DI is ready: mentions and hashtags are shown but not clickable.
            Debug.WriteLine($"[FormattedTextView] MainViewModel unavailable: {ex.Message}");
        }
        return _main;
    }
}
