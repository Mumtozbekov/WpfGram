using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

using WpfGram.Services.Telegram;
using WpfGram.ViewModels;

namespace WpfGram.Controls
{
    /// <summary>
    /// The reactions a message accepts (GetMessageAvailableReactions): a quick row of
    /// <see cref="ReactionRules.QuickCount"/> and "more" for the rest. Raises <see cref="Picked"/> with the key.
    /// </summary>
    public partial class ReactionPicker : UserControl
    {
        public ReactionPicker()
        {
            InitializeComponent();
        }

        /// <summary>A reaction was clicked (its <see cref="ReactionRules"/> key).</summary>
        public event Action<string>? Picked;

        /// <summary>Raised when the full grid opens or closes (the host may need to re-place itself).</summary>
        public event Action? SizeMayChange;

        /// <summary>True once loaded with at least one reaction.</summary>
        public bool HasReactions { get; private set; }

        /// <summary>Asks TDLib which reactions the message takes and shows them. UI thread only.</summary>
        public async Task LoadAsync(ReactionService service, long chatId, long messageId)
        {
            var available = await service.GetAvailableAsync(chatId, messageId);
            var options = available.Select(key => new ReactionOptionViewModel(key, service)).ToList();
            QuickList.ItemsSource = options.Take(ReactionRules.QuickCount).ToList();
            AllList.ItemsSource = options;
            MoreButton.Visibility = options.Count > ReactionRules.QuickCount ? Visibility.Visible : Visibility.Collapsed;
            HasReactions = options.Count > 0;
        }

        private void Option_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is ReactionOptionViewModel option)
                Picked?.Invoke(option.Key);
        }

        private void More_Checked(object sender, RoutedEventArgs e)
        {
            AllScroll.Visibility = Visibility.Visible;
            SizeMayChange?.Invoke();
        }

        private void More_Unchecked(object sender, RoutedEventArgs e)
        {
            AllScroll.Visibility = Visibility.Collapsed;
            SizeMayChange?.Invoke();
        }
    }
}
