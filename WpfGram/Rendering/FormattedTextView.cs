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

    private static ICommand? _mentionCommand;

    private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not EmojiTextBlock textBlock)
            return;

        var options = new FormattedTextRenderOptions { MentionCommand = GetMentionCommand() };
        // A fresh set of inlines every time: inlines cannot be shared between TextBlocks.
        textBlock.InlinesSource = FormattedTextRenderer.Render(e.NewValue as TdApi.FormattedText, options);
    }

    private static ICommand? GetMentionCommand()
    {
        if (_mentionCommand != null)
            return _mentionCommand;
        try
        {
            _mentionCommand = App.GetRequiredService<MainViewModel>().OpenMentionCommand;
        }
        catch (Exception ex) when (ex is InvalidOperationException || ex is NullReferenceException)
        {
            // Designer, or before DI is ready: mentions are shown but not clickable.
            Debug.WriteLine($"[FormattedTextView] Mention command unavailable: {ex.Message}");
        }
        return _mentionCommand;
    }
}
