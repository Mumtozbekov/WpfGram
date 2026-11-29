using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

using Telegram.Td.Api;

using WpfGram.Utils;

using TdApi = Telegram.Td.Api;

namespace WpfGram.Controls
{
    /// <summary>
    /// Логика взаимодействия для MessagePreviewer.xaml
    /// </summary>
    public partial class MessagePreviewer : UserControl
    {


        public bool IsSelected
        {
            get { return (bool)GetValue(IsSelectedProperty); }
            set { SetValue(IsSelectedProperty, value); /*OnSelectionChanged();*/ }
        }


        // Using a DependencyProperty as the backing store for IsSelected.  This enables animation, styling, binding, etc...
        public static readonly DependencyProperty IsSelectedProperty =
            DependencyProperty.Register("IsSelected", typeof(bool), typeof(MessagePreviewer), new PropertyMetadata(false));


        public MessagePreviewer()
        {
            InitializeComponent();
            // The text is built in code, so it is rebuilt when the UI language changes (only while shown).
            Loaded += (_, _) => Localization.LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
            Unloaded += (_, _) => Localization.LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
        }

        private void OnLanguageChanged() => OnDataContextChanged(this, new DependencyPropertyChangedEventArgs());

        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();

            DataContextChanged += OnDataContextChanged;
            OnDataContextChanged(null, new DependencyPropertyChangedEventArgs());
        }

        // A preview is one line: TDLib separates lines with "\n" (Environment.NewLine is "\r\n" on Windows).
        private static string OneLine(string text) => text.Trim().Replace("\r\n", " ").Replace('\n', ' ');

        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            //Content.Foreground = Resources["SecondaryForeground"] as SolidColorBrush;
            MediaPreview.Visibility = Visibility.Collapsed;
            switch (DataContext)
            {
                case TdApi.MessagePhoto mp:
                    Content.Text = string.IsNullOrEmpty(mp.Caption.Text) ? " " + WpfGram.Localization.L.Tr("Kind_Photo") : mp.Caption.Text.Trim().Replace("\n", " ");
                    MediaPreview.Source = mp.Photo.Minithumbnail.Data.ToImage();
                    MediaPreview.Visibility = Visibility.Visible;
                    // Content.Foreground = Resources["LinksForeground"] as SolidColorBrush;

                    break;
                case TdApi.MessageVideo mv:
                    Content.Text = string.IsNullOrEmpty(mv.Caption.Text) ? " " + WpfGram.Localization.L.Tr("Kind_Video") : OneLine(mv.Caption.Text);
                    MediaPreview.Source = mv.Video.Minithumbnail?.Data.ToImage();
                    MediaPreview.Visibility = Visibility.Visible;
                    //Content.Foreground = Resources["LinksForeground"] as SolidColorBrush;

                    break;
                case TdApi.MessageDocument md:
                    Content.Text = string.IsNullOrEmpty(md.Caption?.Text)
                        ? "📄 " + Media.FileSafety.SanitizeFileName(md.Document.FileName, WpfGram.Localization.L.Tr("Kind_File"))
                        : md.Caption.Text.Trim().Replace('\n', ' ');
                    break;
                case TdApi.MessageVideoNote vn:
                    Content.Text = $"{WpfGram.Localization.L.Tr("Kind_VideoMessage")} ({Media.MediaFiles.FormatDuration(vn.VideoNote.Duration)})";
                    MediaPreview.Source = vn.VideoNote.Minithumbnail?.Data.ToImage();
                    MediaPreview.Visibility = MediaPreview.Source != null ? Visibility.Visible : Visibility.Collapsed;
                    break;
                case TdApi.MessageAudio au:
                    Content.Text = "🎵 " + (string.IsNullOrWhiteSpace(au.Audio.Title)
                        ? Media.FileSafety.SanitizeFileName(au.Audio.FileName, WpfGram.Localization.L.Tr("Kind_Music"))
                        : string.IsNullOrWhiteSpace(au.Audio.Performer) ? au.Audio.Title : $"{au.Audio.Performer} — {au.Audio.Title}");
                    break;
                case TdApi.MessageVoiceNote mv:
                    Content.Text = $"{WpfGram.Localization.L.Tr("Kind_VoiceMessage")} ({Media.MediaFiles.FormatDuration(mv.VoiceNote.Duration)})";
                    //Content.Foreground = Resources["LinksForeground"] as SolidColorBrush;
                    break;
                case TdApi.MessageText mt:
                    Content.Text = OneLine(mt.Text.Text);
                    break;
                case TdApi.MessageAnimatedEmoji ma:
                    Content.Text = ma.Emoji;
                    break;
                case TdApi.MessageCall mc:
                    {
                        switch (mc.DiscardReason)
                        {
                            case CallDiscardReasonMissed:
                                Content.Text = WpfGram.Localization.L.Tr("Kind_MissedCall");
                                break;
                            case CallDiscardReasonDeclined:
                                Content.Text = WpfGram.Localization.L.Tr("Kind_CancelledCall");
                                break;
                        }
                    }
                    break;
                case TdApi.MessageSticker ms:
                    Content.Text = ms.Sticker.Emoji + " " + WpfGram.Localization.L.Tr("Kind_Sticker");
                    //  Content.Foreground = Resources["LinksForeground"] as SolidColorBrush;
                    break;
                case TdApi.MessageAnimation ma:
                    //     MediaPreview.Source = ma.Animation.Thumbnail.File..ToImage();
                    Content.Text = WpfGram.Localization.L.Tr("Kind_Gif");
                    //  Content.Foreground = Resources["LinksForeground"] as SolidColorBrush;
                    break;

                default:
                    break;
            }
        }


    }
}
