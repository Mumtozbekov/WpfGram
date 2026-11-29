using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

using WpfGram.ViewModels;

namespace WpfGram.Controls
{
    /// <summary>
    /// The emoji tab of the composer panel. A click inserts the emoji; holding one with skin tones for
    /// <see cref="HoldDelay"/> opens its five variants instead.
    /// </summary>
    public partial class EmojiPanel : UserControl
    {
        private static readonly TimeSpan HoldDelay = TimeSpan.FromMilliseconds(400);

        private readonly DispatcherTimer _holdTimer;
        private Border? _pressedCell;
        private ScrollViewer? _scroll;

        public EmojiPanel()
        {
            InitializeComponent();
            _holdTimer = new DispatcherTimer(DispatcherPriority.Input, Dispatcher) { Interval = HoldDelay };
            _holdTimer.Tick += (_, _) =>
            {
                _holdTimer.Stop();
                if (_pressedCell != null)
                    OpenTones(_pressedCell);
            };
            // A click anywhere else in the panel closes the tone popup.
            PreviewMouseLeftButtonDown += (_, e) =>
            {
                if (TonePopup.IsOpen && !TonePopup.Child.IsMouseOver)
                    TonePopup.IsOpen = false;
            };
        }

        private EmojiPanelViewModel? ViewModel => DataContext as EmojiPanelViewModel;

        /// <summary>The panel opened: refresh the recent row and start at the top. UI thread.</summary>
        public void OnOpened()
        {
            ViewModel?.Refresh();
            FindScrollViewer()?.ScrollToVerticalOffset(0);
            UpdateCurrentSection();
        }

        /// <summary>The panel closed: drop a held emoji's popup.</summary>
        public void OnClosed()
        {
            _holdTimer.Stop();
            _pressedCell = null;
            TonePopup.IsOpen = false;
        }

        private void Cell_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (sender is not Border { DataContext: EmojiCellViewModel cell } border)
                return;
            e.Handled = true;
            _pressedCell = border;
            if (cell.HasSkinTones)
                _holdTimer.Start();
        }

        private void Cell_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            bool wasPressed = ReferenceEquals(sender, _pressedCell);
            bool held = !_holdTimer.IsEnabled && TonePopup.IsOpen;
            _holdTimer.Stop();
            _pressedCell = null;
            // Released over the cell before the hold delay: a plain click.
            if (wasPressed && !held && sender is Border { DataContext: EmojiCellViewModel cell })
            {
                e.Handled = true;
                ViewModel?.Pick(cell.Emoji);
            }
        }

        private void Cell_MouseLeave(object sender, MouseEventArgs e)
        {
            if (!ReferenceEquals(sender, _pressedCell))
                return;
            _holdTimer.Stop();
            _pressedCell = null;
        }

        private void OpenTones(Border cell)
        {
            if (cell.DataContext is not EmojiCellViewModel vm || !vm.HasSkinTones)
                return;
            ToneList.ItemsSource = vm.AllTones;
            TonePopup.PlacementTarget = cell;
            // Centred over the held cell (6 cells of 42 + padding 4 + shadow margin 12 on each side).
            TonePopup.HorizontalOffset = -(6 * 42 + 2 * 4 + 2 * 12 - cell.ActualWidth) / 2;
            TonePopup.VerticalOffset = 12;
            TonePopup.IsOpen = true;
        }

        private void Tone_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is string emoji)
            {
                e.Handled = true;
                TonePopup.IsOpen = false;
                ViewModel?.Pick(emoji);
            }
        }

        private void Category_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is not EmojiCategoryTab tab || ViewModel is not { } vm)
                return;
            if (vm.IsSearching)
                vm.SearchText = string.Empty; // back to the categories first
            FindScrollViewer()?.ScrollToVerticalOffset(vm.OffsetOf(tab.Section));
            vm.SetCurrentSection(tab.Section);
        }

        private void Grid_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            TonePopup.IsOpen = false;
            UpdateCurrentSection();
        }

        private void UpdateCurrentSection()
        {
            if (ViewModel is { IsSearching: false } vm && FindScrollViewer() is { } scroll)
                vm.SetCurrentSection(vm.SectionAt(scroll.VerticalOffset));
        }

        private ScrollViewer? FindScrollViewer()
        {
            if (_scroll != null)
                return _scroll;
            DependencyObject? d = Grid;
            while (d != null && d is not ScrollViewer)
                d = VisualTreeHelper.GetChildrenCount(d) > 0 ? VisualTreeHelper.GetChild(d, 0) : null;
            return _scroll = d as ScrollViewer;
        }
    }
}
