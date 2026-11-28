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
        public MainPage(INavigationService navigationService, IPageService pageService, MainViewModel viewModel) : this()
        {
            DataContext = viewModel;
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

        private void FocusComposer()
        {
            tbMessage.Focus();
            tbMessage.CaretIndex = tbMessage.Text?.Length ?? 0;
        }

        // Enter sends (or saves the edit), Shift+Enter inserts a new line (AcceptsReturn).
        private void TbMessage_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
                return;

            e.Handled = true; // never a bare new line on Enter
            var command = viewModel?.SendMessageCommand;
            if (command != null && command.CanExecute(null))
                command.Execute(null);
        }

        // Ctrl+K / Ctrl+F: the chat search box. Esc closes one thing at a time: the search the focus is
        // in first, then reply/edit, then the in-chat search, then the chat search.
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
        private void ListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (e.AddedItems.Count > 0 && e.AddedItems[0] is ChatViewModel chat)
                viewModel?.SelectChatFromList(chat);
        }

    }
}
