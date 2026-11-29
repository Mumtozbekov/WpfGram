using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;
using System.Windows.Threading;

using Wpf.Ui;

using WpfGram.Extensions;
using WpfGram.ViewModels;

namespace WpfGram.Pages
{
    /// <summary>
    /// Логика взаимодействия для MainPage.xaml
    /// </summary>
    public partial class MainPage : Page
    {
        private MainViewModel viewModel => DataContext as MainViewModel;
        public MainPage()
        {
            InitializeComponent();
        }
        private readonly INavigationService? _navigation;
        private readonly WpfGram.Shell.ISettingsService? _settings;

        public MainPage(INavigationService navigationService, IPageService pageService, MainViewModel viewModel,
            WpfGram.Shell.ISettingsService settings, EmojiPanelViewModel emojiPanel, StickerPanelViewModel stickerPanel) : this()
        {
            DataContext = viewModel;
            EmojiPanelControl.DataContext = emojiPanel;
            emojiPanel.EmojiPicked += InsertIntoComposer;
            StickerPanelControl.DataContext = stickerPanel;
            stickerPanel.StickerPicked += sticker =>
            {
                EmojiPopup.IsOpen = false; // a sticker is sent at once, like a message
                viewModel.SendStickerAsync(sticker).Forget();
            };
            _navigation = navigationService;
            _settings = settings;
            ChatListColumn.Width = new GridLength(WpfGram.Shell.AppSettings.ClampChatListWidth(settings.Current.ChatListWidth));
            //navigationService.SetNavigationControl(NavigationStore);
            viewModel.ComposerFocusRequested += FocusComposer;
            viewModel.SearchFocusRequested += FocusSearch;
            viewModel.ChatSearchFocusRequested += () => Dispatcher.InvokeAsync(() =>
            {
                ChatSearchBox.Focus();
                ChatSearchBox.SelectAll();
            }, DispatcherPriority.Input);
            viewModel.ScrollToMessageRequested += ScrollToMessage;
            PreviewKeyDown += Page_PreviewKeyDown;
        }

        private void FocusSearch()
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
        }

        // After a jump the list was just rebuilt: wait until its containers exist, then bring the message into view.
        private void ScrollToMessage(MessageViewModel message)
        {
            Dispatcher.InvokeAsync(() =>
            {
                messagesList.UpdateLayout();
                messagesList.ScrollIntoView(message);
            }, DispatcherPriority.Loaded);
        }

        #region Emoji panel

        // StaysOpen=False closes the popup on the mouse down that also clicks the toggle; without this the
        // click would open it again at once.
        private long _emojiClosedAt;

        private void EmojiButton_Click(object sender, RoutedEventArgs e)
        {
            bool justClosed = Environment.TickCount64 - _emojiClosedAt < 250;
            EmojiPopup.IsOpen = !justClosed && !EmojiPopup.IsOpen;
            EmojiButton.IsChecked = EmojiPopup.IsOpen;
        }

        private void EmojiPopup_Opened(object? sender, EventArgs e)
        {
            EmojiButton.IsChecked = true;
            if (StickerTab.IsChecked == true)
                StickerPanelControl.OnShownAsync().Forget();
            else
                EmojiPanelControl.OnOpened();
        }

        private void EmojiPopup_Closed(object? sender, EventArgs e)
        {
            _emojiClosedAt = Environment.TickCount64;
            EmojiButton.IsChecked = false;
            EmojiPanelControl.OnClosed();
            StickerPanelControl.OnHidden();
        }

        // Emoji | Stickers. The sticker tab loads its sets the first time it is shown.
        private void PanelTab_Checked(object sender, RoutedEventArgs e)
        {
            if (EmojiPanelControl == null || StickerPanelControl == null)
                return; // during InitializeComponent
            bool stickers = StickerTab.IsChecked == true;
            EmojiPanelControl.Visibility = stickers ? Visibility.Collapsed : Visibility.Visible;
            StickerPanelControl.Visibility = stickers ? Visibility.Visible : Visibility.Collapsed;
            if (stickers)
            {
                EmojiPanelControl.OnClosed();
                StickerPanelControl.OnShownAsync().Forget();
            }
            else
            {
                StickerPanelControl.OnHidden();
                EmojiPanelControl.OnOpened();
            }
        }

        /// <summary>Puts <paramref name="text"/> at the caret (replacing a selection); the panel stays open.</summary>
        private void InsertIntoComposer(string text)
        {
            int start = tbMessage.SelectionStart;
            tbMessage.SelectedText = text;
            tbMessage.CaretIndex = start + text.Length;
            tbMessage.SelectionLength = 0;
        }

        #endregion

        private void FocusComposer()
        {
            tbMessage.Focus();
            tbMessage.CaretIndex = tbMessage.Text?.Length ?? 0;
        }

        // Enter sends (or saves the edit), Shift+Enter inserts a new line (AcceptsReturn).
        // Ctrl+V with an image or files on the clipboard opens the send dialog instead of pasting text.
        private async void TbMessage_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control && viewModel != null)
            {
                try
                {
                    if (Clipboard.ContainsFileDropList())
                    {
                        e.Handled = true;
                        var files = Clipboard.GetFileDropList().Cast<string>().ToList();
                        await viewModel.SendFilesAsync(files);
                    }
                    else if (Clipboard.ContainsImage() && Clipboard.GetImage() is { } image)
                    {
                        e.Handled = true;
                        await viewModel.SendClipboardImageAsync(image);
                    }
                }
                catch (System.Runtime.InteropServices.ExternalException ex)
                {
                    // The clipboard is held by another app: fall back to a normal paste.
                    System.Diagnostics.Debug.WriteLine($"[MainPage] Clipboard: {ex.Message}");
                }
                return;
            }

            if (e.Key != Key.Enter || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
                return;

            e.Handled = true; // never a bare new line on Enter
            var command = viewModel?.SendMessageCommand;
            if (command != null && command.CanExecute(null))
                command.Execute(null);
        }

        // Ctrl+K / Ctrl+F: the chat search box. Esc closes one thing at a time: the search the focus is
        // in first, then reply/edit, then the in-chat search, then the chat search.
        private void OnOpenSettings(object sender, RoutedEventArgs e)
        {
            tgb.IsChecked = false; // close the drawer
            _navigation?.Navigate(typeof(SettingsPage));
        }

        private void Page_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            var vm = viewModel;
            if (vm == null)
                return;

            if ((e.Key == Key.K || e.Key == Key.F) && Keyboard.Modifiers == ModifierKeys.Control)
            {
                FocusSearch();
                e.Handled = true;
                return;
            }
            if (e.Key != Key.Escape)
                return;

            if (vm.IsSearchActive && SearchBox.IsKeyboardFocusWithin)
                vm.ClearSearchCommand.Execute(null);
            else if (vm.IsChatSearchOpen && ChatSearchBox.IsKeyboardFocusWithin)
                vm.CloseChatSearchCommand.Execute(null);
            else if (vm.IsComposerPanelVisible)
                vm.CancelComposerCommand.Execute(null);
            else if (vm.IsChatSearchOpen)
                vm.CloseChatSearchCommand.Execute(null);
            else if (vm.IsSearchActive)
                vm.ClearSearchCommand.Execute(null);
            else
                return;
            e.Handled = true;
        }

        // In the in-chat search box: Enter = older match (↑), Shift+Enter = newer match (↓).
        private void ChatSearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter || viewModel == null)
                return;
            e.Handled = true;
            var command = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)
                ? viewModel.ChatSearchNewerCommand
                : viewModel.ChatSearchOlderCommand;
            if (command.CanExecute(null))
                command.Execute(null);
        }

        // Near the end of the search results: the next page of "Xabarlar".
        private void SearchResults_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (sender is ScrollViewer scv && scv.ScrollableHeight > 0
                && scv.VerticalOffset >= scv.ScrollableHeight - 100
                && viewModel?.LoadMoreSearchMessagesCommand is { } command && command.CanExecute(null))
                command.Execute(null);
        }

        // Only a chat the user picked opens; the list losing its selection (tab switch, chat scrolled out
        // of the window) leaves the open chat alone. SelectedItem is bound one-way.
        #region Voice recording (hold the mic button)

        // How far left (px) the pointer must slide to cancel the recording.
        private const double CancelDistance = 80;
        private Point _micPressPoint;

        private void Mic_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (viewModel == null)
                return;
            e.Handled = true;
            _micPressPoint = e.GetPosition(this);
            btnMic.CaptureMouse(); // keep receiving moves and the release outside the button
            viewModel.StartRecording();
            if (!viewModel.IsRecording)
                btnMic.ReleaseMouseCapture();
        }

        private void Mic_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (viewModel is { IsRecording: true } vm)
                vm.IsRecordingCancelArmed = e.GetPosition(this).X - _micPressPoint.X < -CancelDistance;
        }

        private async void Mic_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            btnMic.ReleaseMouseCapture(); // raises LostMouseCapture, which ignores a finished recording
            await FinishOrCancelRecordingAsync();
        }

        // E.g. the window lost focus while the button was held.
        private async void Mic_LostMouseCapture(object sender, MouseEventArgs e) => await FinishOrCancelRecordingAsync();

        private async System.Threading.Tasks.Task FinishOrCancelRecordingAsync()
        {
            if (viewModel is not { IsRecording: true } vm)
                return;
            if (vm.IsRecordingCancelArmed)
                vm.CancelRecording();
            else
                await vm.FinishRecordingAsync();
        }

        #endregion

        #region Drag & drop

        private void Conversation_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) && viewModel?.SelectedChat != null
                ? DragDropEffects.Copy
                : DragDropEffects.None;
            e.Handled = true;
        }

        private async void Conversation_Drop(object sender, DragEventArgs e)
        {
            if (viewModel == null || e.Data.GetData(DataFormats.FileDrop) is not string[] files)
                return;
            e.Handled = true;
            await viewModel.SendFilesAsync(files);
        }

        #endregion

        // The chat list width (320–420 px) is kept between starts.
        private void ChatListSplitter_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
        {
            double width = WpfGram.Shell.AppSettings.ClampChatListWidth(ChatListColumn.ActualWidth);
            _settings?.Update(s => s.ChatListWidth = width);
        }

        private void ListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (e.AddedItems.Count > 0 && e.AddedItems[0] is ChatViewModel chat)
                viewModel?.SelectChatFromList(chat);
        }

    }
}
