using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Input;

namespace WpfGram.Controls
{
    /// <summary>A chat the message can be forwarded to.</summary>
    public sealed record ForwardTarget(long ChatId, string Title, string? PhotoPath);

    /// <summary>Content of the forward dialog: a search box that filters the loaded chats by title.</summary>
    public partial class ForwardChatPicker : UserControl
    {
        private readonly IReadOnlyList<ForwardTarget> _all;

        public ForwardChatPicker() : this(Array.Empty<ForwardTarget>())
        {
        }

        public ForwardChatPicker(IReadOnlyList<ForwardTarget> chats)
        {
            InitializeComponent();
            _all = chats;
            ChatsList.ItemsSource = _all;
            ChatsList.SelectionChanged += (_, _) => SelectionChanged?.Invoke(Selected);
            Loaded += (_, _) => SearchBox.Focus();
        }

        public ForwardTarget? Selected => ChatsList.SelectedItem as ForwardTarget;

        /// <summary>Raised when the selection changes (null when nothing is selected).</summary>
        public event Action<ForwardTarget?>? SelectionChanged;

        /// <summary>Raised on double click: the dialog can close at once.</summary>
        public event Action<ForwardTarget>? Chosen;

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            string query = SearchBox.Text?.Trim() ?? string.Empty;
            // Local filter over the loaded chats only; server-side search comes later.
            ChatsList.ItemsSource = query.Length == 0
                ? _all
                : _all.Where(c => c.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToList();
        }

        private void ChatsList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (Selected is { } target)
                Chosen?.Invoke(target);
        }
    }
}
