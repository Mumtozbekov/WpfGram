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
            PreviewKeyDown += Page_PreviewKeyDown;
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

        // Esc leaves reply/edit mode wherever the focus is on the page.
        private void Page_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && viewModel is { IsComposerPanelVisible: true } vm)
            {
                vm.CancelComposerCommand.Execute(null);
                e.Handled = true;
            }
        }

        private void ListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {

            viewModel?.ChatSelectionChanged(e);

        }

    }
}
