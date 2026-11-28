using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

using Telegram.Td.Api;

using Wpf.Ui.Controls;

using WpfGram.Media;
using WpfGram.Rendering;
using WpfGram.Services.Telegram;
using WpfGram.ViewModels;

using TdFile = Telegram.Td.Api.File;

namespace WpfGram.Controls
{
    /// <summary>
    /// A file (MessageDocument) or music (MessageAudio): icon, name, size, download progress with cancel,
    /// then Open / Show in folder. The name shown is sanitized (no bidi tricks hiding the extension).
    /// </summary>
    public partial class DocumentMessageContent : UserControl
    {
        private readonly FileTransfer? _transfer;
        private readonly string _displayName = string.Empty;
        private readonly bool _isAudio;

        public DocumentMessageContent()
        {
            InitializeComponent();
        }

        public DocumentMessageContent(MessageViewModel message) : this()
        {
            TdFile? file = null;
            FormattedText? caption = null;
            switch (message.Content)
            {
                case MessageDocument d:
                    file = d.Document.DocumentValue;
                    _displayName = FileSafety.SanitizeFileName(d.Document.FileName, "file");
                    caption = d.Caption;
                    break;
                case MessageAudio a:
                    file = a.Audio.AudioValue;
                    _isAudio = true;
                    string title = string.Join(" — ", new[] { a.Audio.Performer, a.Audio.Title }.Where(s => !string.IsNullOrWhiteSpace(s)));
                    _displayName = title.Length > 0 ? FileSafety.SanitizeFileName(title, "audio", 120) : FileSafety.SanitizeFileName(a.Audio.FileName, "audio");
                    caption = a.Caption;
                    break;
            }

            NameText.Text = _displayName;
            NameText.ToolTip = _displayName;
            FormattedTextView.SetText(CaptionText, caption);
            CaptionText.Visibility = string.IsNullOrEmpty(caption?.Text) ? Visibility.Collapsed : Visibility.Visible;

            if (file != null)
            {
                try
                {
                    _transfer = new FileTransfer(file, App.GetRequiredService<FileStore>());
                    DataContext = _transfer;
                    _transfer.PropertyChanged += OnTransferChanged; // same lifetime as this control
                    Loaded += (_, _) => _transfer.Attach();
                    Unloaded += (_, _) => _transfer.Detach();
                }
                catch (InvalidOperationException)
                {
                    // Designer.
                }
            }
            Refresh();
        }

        /// <summary>For the ProgressRing (0..100).</summary>
        public double ProgressPercent => (_transfer?.Progress ?? 0) * 100;

        private void OnTransferChanged(object? sender, PropertyChangedEventArgs e) => Refresh();

        private void Refresh()
        {
            ProgressRing.Progress = ProgressPercent;
            if (_transfer == null)
            {
                DetailsText.Text = string.Empty;
                return;
            }

            string ext = Path.GetExtension(_displayName).TrimStart('.').ToUpperInvariant();
            DetailsText.Text = _transfer.IsDownloading || ext.Length == 0 || ext.Length > 6
                ? _transfer.SizeText
                : $"{_transfer.SizeText} · {ext}";

            if (_transfer.IsDownloading)
            {
                ActionIcon.Symbol = SymbolRegular.Dismiss24;
                ActionButton.ToolTip = WpfGram.Localization.L.Tr("Common_Cancel");
            }
            else if (_transfer.IsCompleted)
            {
                ActionIcon.Symbol = _isAudio ? SymbolRegular.MusicNote224 : SymbolRegular.Document24;
                ActionButton.ToolTip = WpfGram.Localization.L.Tr("Document_Open");
            }
            else
            {
                ActionIcon.Symbol = SymbolRegular.ArrowDownload24;
                ActionButton.ToolTip = WpfGram.Localization.L.Tr("Document_Download");
            }
        }

        private async void ActionButton_Click(object sender, RoutedEventArgs e)
        {
            if (_transfer == null)
                return;
            if (_transfer.IsDownloading)
                await _transfer.CancelAsync();
            else if (_transfer.IsCompleted && _transfer.LocalPath != null)
                await FileOpener.OpenAsync(_transfer.LocalPath, _displayName);
            else
                await _transfer.DownloadAsync();
        }

        private async void Open_Click(object sender, RoutedEventArgs e)
        {
            if (_transfer?.LocalPath != null)
                await FileOpener.OpenAsync(_transfer.LocalPath, _displayName);
        }

        private void ShowInFolder_Click(object sender, RoutedEventArgs e)
        {
            if (_transfer?.LocalPath != null)
                FileOpener.ShowInFolder(_transfer.LocalPath);
        }
    }
}
