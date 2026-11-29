using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

using WpfGram.Media;

namespace WpfGram.Controls
{
    /// <summary>
    /// Draws a voice note waveform (unpacked 0..31 values) as rounded bars; bars before
    /// <see cref="Progress"/> use <see cref="PlayedBrush"/> (set from XAML: WgWavePlayed / WgWave). Clicking raises <see cref="SeekRequested"/>.
    /// </summary>
    public sealed class WaveformView : FrameworkElement
    {
        // Design: 3 px bars, 2 px apart, radius 2 (1.5 is the most a 3 px bar can round), at most 26 px tall.
        private const double BarWidth = 3;
        private const double BarGap = 2;
        private const double BarRadius = 1.5;
        private const double MaxBarHeight = 26;
        private const double MinBarHeight = 2;

        public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
            nameof(Values), typeof(int[]), typeof(WaveformView),
            new FrameworkPropertyMetadata(Array.Empty<int>(), FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
            nameof(Progress), typeof(double), typeof(WaveformView),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty PlayedBrushProperty = DependencyProperty.Register(
            nameof(PlayedBrush), typeof(Brush), typeof(WaveformView),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty RemainingBrushProperty = DependencyProperty.Register(
            nameof(RemainingBrush), typeof(Brush), typeof(WaveformView),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        public int[] Values
        {
            get => (int[])GetValue(ValuesProperty);
            set => SetValue(ValuesProperty, value);
        }

        /// <summary>0..1.</summary>
        public double Progress
        {
            get => (double)GetValue(ProgressProperty);
            set => SetValue(ProgressProperty, value);
        }

        public Brush PlayedBrush
        {
            get => (Brush)GetValue(PlayedBrushProperty);
            set => SetValue(PlayedBrushProperty, value);
        }

        public Brush RemainingBrush
        {
            get => (Brush)GetValue(RemainingBrushProperty);
            set => SetValue(RemainingBrushProperty, value);
        }

        /// <summary>(fraction 0..1) The user clicked the waveform.</summary>
        public event Action<double>? SeekRequested;

        public WaveformView()
        {
            Cursor = Cursors.Hand;
        }

        protected override Size MeasureOverride(Size availableSize) =>
            new(double.IsInfinity(availableSize.Width) ? 200 : availableSize.Width, MaxBarHeight);

        protected override void OnRender(DrawingContext dc)
        {
            double width = ActualWidth, height = ActualHeight;
            // Transparent background so the whole area is clickable.
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, height));

            int barCount = Math.Max(1, (int)((width + BarGap) / (BarWidth + BarGap)));
            var bars = Waveform.ToBars(Values ?? Array.Empty<int>(), barCount);
            double playedUntil = Math.Clamp(Progress, 0, 1) * width;

            for (int i = 0; i < bars.Length; i++)
            {
                double x = i * (BarWidth + BarGap);
                double h = Math.Max(MinBarHeight, bars[i] * height);
                var rect = new Rect(x, (height - h) / 2, BarWidth, h);
                dc.DrawRoundedRectangle(x + BarWidth / 2 <= playedUntil ? PlayedBrush : RemainingBrush, null, rect, BarRadius, BarRadius);
            }
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (ActualWidth > 0)
                SeekRequested?.Invoke(Math.Clamp(e.GetPosition(this).X / ActualWidth, 0, 1));
            e.Handled = true;
        }
    }
}
