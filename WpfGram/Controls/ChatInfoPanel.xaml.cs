using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;

using WpfGram.ViewModels;

namespace WpfGram.Controls
{
    /// <summary>
    /// The chat info panel (profile, group, channel). DataContext: <see cref="InfoPanelViewModel"/>.
    /// </summary>
    public partial class ChatInfoPanel : UserControl
    {
        // Load the next page of members / shared media this many pixels before the end.
        private const double LoadMoreThreshold = 200;

        public ChatInfoPanel()
        {
            InitializeComponent();
            DataContextChanged += OnDataContextChanged;
        }

        // Another chat is shown: start from its top.
        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (e.OldValue is InfoPanelViewModel oldVm)
                oldVm.PropertyChanged -= OnViewModelPropertyChanged;
            if (e.NewValue is InfoPanelViewModel newVm)
                newVm.PropertyChanged += OnViewModelPropertyChanged;
            Scroll.ScrollToTop();
        }

        private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(InfoPanelViewModel.Chat))
                Scroll.ScrollToTop();
        }

        private void Scroll_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (DataContext is not InfoPanelViewModel vm || !vm.HasMoreInTab || e.VerticalChange <= 0)
                return;
            if (Scroll.VerticalOffset + Scroll.ViewportHeight >= Scroll.ExtentHeight - LoadMoreThreshold
                && vm.LoadMoreCommand.CanExecute(null))
                vm.LoadMoreCommand.Execute(null);
        }
    }
}
