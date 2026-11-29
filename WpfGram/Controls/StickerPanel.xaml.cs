using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

using WpfGram.Emoji;
using WpfGram.ViewModels;

namespace WpfGram.Controls
{
    /// <summary>
    /// The sticker tab of the composer panel. Pictures are loaded only for cells on screen and released when
    /// their container is recycled; a TGS sticker animates only while the mouse is over it.
    /// </summary>
    public partial class StickerPanel : UserControl
    {
        private ScrollViewer? _scroll;
        private Border? _animatedCell;
        private AnimatedStickerView? _animation;

        public StickerPanel()
        {
            InitializeComponent();
        }

        private StickerPanelViewModel? ViewModel => DataContext as StickerPanelViewModel;

        /// <summary>The tab is shown: (re)load the sets if needed. UI thread.</summary>
        public async Task OnShownAsync()
        {
            if (ViewModel is not { } vm)
                return;
            var before = vm.Rows;
            await vm.OpenAsync();
            if (!ReferenceEquals(before, vm.Rows))
                FindScrollViewer()?.ScrollToVerticalOffset(0);
            UpdateCurrentSection();
        }

        /// <summary>The panel closed or switched to emoji: stop a running animation.</summary>
        public void OnHidden() => StopAnimation();

        private void Row_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e) => RequestSection(sender);

        private void Row_Loaded(object sender, RoutedEventArgs e) => RequestSection(sender);

        private void RequestSection(object sender)
        {
            if ((sender as FrameworkElement)?.DataContext is EmojiGridRow<StickerItemViewModel> row && ((FrameworkElement)sender).IsLoaded)
                ViewModel?.EnsureSectionLoaded(row.Section);
        }

        private void Cell_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            // Recycled container: the old sticker leaves the screen, the new one arrives.
            if (ReferenceEquals(sender, _animatedCell))
                StopAnimation();
            (e.OldValue as StickerItemViewModel)?.ReleaseImage();
            if (((FrameworkElement)sender).IsLoaded)
                (e.NewValue as StickerItemViewModel)?.EnsureImage();
        }

        private void Cell_Loaded(object sender, RoutedEventArgs e) =>
            ((sender as FrameworkElement)?.DataContext as StickerItemViewModel)?.EnsureImage();

        private void Cell_Unloaded(object sender, RoutedEventArgs e)
        {
            if (ReferenceEquals(sender, _animatedCell))
                StopAnimation();
            ((sender as FrameworkElement)?.DataContext as StickerItemViewModel)?.ReleaseImage();
        }

        private void Cell_MouseEnter(object sender, MouseEventArgs e)
        {
            if (sender is not Border { DataContext: StickerItemViewModel { AnimatesOnHover: true } item, Child: Grid host } cell)
                return;
            StopAnimation();

            var animation = new AnimatedStickerView
            {
                DataContext = item.Sticker,
                AnimationSize = 64,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
            };
            // Hide the still picture only once frames are drawn, so the cell never goes blank.
            animation.AnimationStarted += (_, _) =>
            {
                if (ReferenceEquals(animation, _animation) && FindStill(host) is { } still)
                    still.Opacity = 0;
            };
            _animatedCell = cell;
            _animation = animation;
            host.Children.Add(animation);
        }

        private void Cell_MouseLeave(object sender, MouseEventArgs e)
        {
            if (ReferenceEquals(sender, _animatedCell))
                StopAnimation();
        }

        private void StopAnimation()
        {
            if (_animatedCell?.Child is Grid host && _animation != null)
            {
                host.Children.Remove(_animation); // Unloaded stops its Lottie timer
                if (FindStill(host) is { } still)
                    still.Opacity = 1;
            }
            _animation = null;
            _animatedCell = null;
        }

        private void Cell_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is StickerItemViewModel { Sticker: not null } item)
            {
                e.Handled = true;
                ViewModel?.Pick(item);
            }
        }

        private void SetIcon_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            (e.OldValue as StickerSectionViewModel)?.Icon?.ReleaseImage();
            (e.NewValue as StickerSectionViewModel)?.Icon?.EnsureImage();
        }

        private void SetIcon_Loaded(object sender, RoutedEventArgs e) =>
            ((sender as FrameworkElement)?.DataContext as StickerSectionViewModel)?.Icon?.EnsureImage();

        private void Set_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is not StickerSectionViewModel section || ViewModel is not { } vm)
                return;
            FindScrollViewer()?.ScrollToVerticalOffset(vm.OffsetOf(section.Section));
            vm.SetCurrentSection(section.Section);
        }

        private void Grid_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (e.VerticalChange != 0)
                StopAnimation();
            UpdateCurrentSection();
        }

        private void UpdateCurrentSection()
        {
            if (ViewModel is not { } vm || FindScrollViewer() is not { } scroll)
                return;
            int section = vm.SectionAt(scroll.VerticalOffset);
            vm.SetCurrentSection(section);
            if (section >= 0 && section < vm.Sections.Count)
                SetList.ScrollIntoView(vm.Sections[section]);
        }

        private static Image? FindStill(Panel host)
        {
            foreach (var child in host.Children)
            {
                if (child is Image image)
                    return image;
            }
            return null;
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
