using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Telegram.Td.Api;

using WpfGram.Extensions;
using WpfGram.Helpers;
using WpfGram.Media;
using WpfGram.Services.Telegram;

namespace WpfGram.ViewModels
{
    // Voice notes (play, next, record) and sending files.
    public partial class MainViewModel
    {
        private AudioPlayerService _player = null!;
        private VoiceRecorderService _recorder = null!;
        private FileStore _files = null!;

        private void InitializeMedia(AudioPlayerService player, VoiceRecorderService recorder, FileStore files)
        {
            _player = player;
            _recorder = recorder;
            _files = files;
            _player.PlaybackCompleted += OnVoicePlaybackCompleted;
            _player.PlaybackFailed += message => MessageBox.Show(message, "WpfGram", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        #region Voice notes

        /// <summary>Downloads (if needed) and plays a voice note; marks an incoming one as listened.</summary>
        public async Task PlayVoiceAsync(MessageViewModel message, double startFraction = 0)
        {
            if (message.Content is not MessageVoiceNote voice || voice.VoiceNote?.Voice == null)
                return;

            string path;
            try
            {
                path = await _files.DownloadAsync(voice.VoiceNote.Voice.Id, 32);
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException || ex is InvalidOperationException)
            {
                ShowError("Error_VoiceDownloadFailed", ex);
                return;
            }

            _player.Play(message.Message.ChatId, message.Message.Id, path, voice.VoiceNote.Duration, startFraction);

            if (!message.Message.IsOutgoing && !voice.IsListened)
            {
                voice.IsListened = true;
                _client.SendAsync<Ok>(new OpenMessageContent(message.Message.ChatId, message.Message.Id)).Forget();
            }
        }

        // A voice note ended: continue with the next (newer) voice note of the same chat, if it is loaded.
        private void OnVoicePlaybackCompleted(long chatId, long messageId)
        {
            var chat = FindChat(chatId);
            if (chat == null)
                return;
            int next = MediaFiles.NextNewerIndex(chat.Messages, vm => vm.Message.Id, vm => vm.Content is MessageVoiceNote, messageId);
            if (next >= 0)
                PlayVoiceAsync(chat.Messages[next]).Forget();
        }

        /// <summary>The mic button is held.</summary>
        [ObservableProperty]
        private bool _isRecording;

        [ObservableProperty]
        private string _recordingTime = "0:00";

        /// <summary>The pointer moved far enough left: releasing it cancels instead of sending.</summary>
        [ObservableProperty]
        private bool _isRecordingCancelArmed;

        private DispatcherTimer? _recordingTimer;

        /// <summary>Mic button pressed: starts recording (explains the problem if there is no usable microphone).</summary>
        public void StartRecording()
        {
            if (SelectedChat == null || IsRecording)
                return;

            _player.Stop();
            try
            {
                _recorder.Start();
            }
            catch (MicrophoneUnavailableException ex)
            {
                MessageBox.Show(ex.Message, WpfGram.Localization.L.Tr("Mic_Title"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            IsRecording = true;
            IsRecordingCancelArmed = false;
            RecordingTime = "0:00";
            _recordingTimer ??= CreateRecordingTimer();
            _recordingTimer.Start();
        }

        private DispatcherTimer CreateRecordingTimer()
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            timer.Tick += (_, _) => RecordingTime = MediaFiles.FormatDuration(_recorder.Elapsed.TotalSeconds);
            return timer;
        }

        /// <summary>Released after sliding left (or the chat changed): the recording is thrown away.</summary>
        public void CancelRecording()
        {
            if (!IsRecording)
                return;
            _recorder.Cancel();
            EndRecordingUi();
        }

        /// <summary>Mic button released: finishes the Ogg file and sends it as a voice note.</summary>
        public async Task FinishRecordingAsync()
        {
            if (!IsRecording)
                return;
            var chat = SelectedChat;
            EndRecordingUi();

            RecordedVoice? voice;
            try
            {
                voice = await _recorder.StopAsync();
            }
            catch (MicrophoneUnavailableException ex)
            {
                MessageBox.Show(ex.Message, WpfGram.Localization.L.Tr("Mic_Title"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (voice == null || chat == null)
                return; // too short: Telegram would show an empty voice note

            var content = new InputMessageVoiceNote(new InputFileLocal(voice.Path), voice.DurationSeconds, voice.Waveform, null);
            await SendContentAsync(chat, content);
        }

        private void EndRecordingUi()
        {
            _recordingTimer?.Stop();
            IsRecording = false;
            IsRecordingCancelArmed = false;
        }

        #endregion

        #region Sending files

        /// <summary>📎: pick files, then the send dialog.</summary>
        [RelayCommand]
        private async Task AttachFilesAsync()
        {
            if (SelectedChat == null)
                return;
            var picker = new Microsoft.Win32.OpenFileDialog
            {
                Title = WpfGram.Localization.L.Tr("Attach_Title"),
                Multiselect = true,
                Filter = $"{WpfGram.Localization.L.Tr("Attach_AllFiles")}|*.*|{WpfGram.Localization.L.Tr("Attach_Images")}|*.jpg;*.jpeg;*.png;*.webp;*.bmp|{WpfGram.Localization.L.Tr("Attach_Videos")}|*.mp4;*.mov;*.m4v;*.webm;*.mkv",
            };
            if (picker.ShowDialog() == true)
                await SendFilesAsync(picker.FileNames);
        }

        /// <summary>
        /// Drag &amp; drop, 📎 and pasted files: asks how to send them (dialog with caption), then sends photos
        /// and videos in albums of up to 10 (SendMessageAlbum) and other files one by one.
        /// </summary>
        public async Task SendFilesAsync(IReadOnlyList<string> paths)
        {
            var chat = SelectedChat;
            var files = paths.Where(System.IO.File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (chat == null || files.Count == 0)
                return;

            var choice = await _dialogs.AskSendFilesAsync(files);
            if (choice == null)
                return;

            FormattedText? caption = string.IsNullOrWhiteSpace(choice.Caption) ? null : ParseMarkdown(choice.Caption.Trim());
            var batches = MediaFiles.PlanSend(files, choice.AsMedia);
            var replyTo = CurrentReplyTo();
            bool first = true;
            try
            {
                foreach (var batch in batches)
                {
                    // The caption goes with the first file (of an album: Telegram shows it under the album).
                    var contents = batch.Items
                        .Select((item, i) => CreateInputContent(item, first && i == 0 ? caption : null))
                        .ToArray();

                    if (batch.AsAlbum)
                    {
                        var sent = await _client.SendAsync<Messages>(new SendMessageAlbum(chat.Chat.Id, 0, replyTo, null, contents));
                        foreach (var message in sent.MessagesValue ?? Array.Empty<Message>())
                        {
                            if (message != null)
                                chat.AddNewMessage(message);
                        }
                    }
                    else
                    {
                        chat.AddNewMessage(await _client.SendAsync<Message>(new SendMessage(chat.Chat.Id, 0, replyTo, null, null, contents[0])));
                    }
                    first = false;
                    replyTo = null; // only the first message is the reply
                }
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                ShowError("Error_FileSendFailed", ex);
            }
            if (ComposerMode == ComposerMode.Reply)
                ResetComposer();
        }

        /// <summary>Ctrl+V with an image: saved as PNG in the app's temp folder, then the send dialog.</summary>
        public async Task SendClipboardImageAsync(BitmapSource image)
        {
            if (SelectedChat == null)
                return;
            string path;
            try
            {
                Directory.CreateDirectory(AppPaths.TempDirectory);
                path = Path.Combine(AppPaths.TempDirectory, $"paste-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.png");
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(image));
                using (var stream = System.IO.File.Create(path))
                    encoder.Save(stream);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException)
            {
                ShowError("Error_ImageSaveFailed", ex);
                return;
            }
            await SendFilesAsync(new[] { path });
        }

        private async Task SendContentAsync(ChatViewModel chat, InputMessageContent content)
        {
            try
            {
                chat.AddNewMessage(await _client.SendAsync<Message>(new SendMessage(chat.Chat.Id, 0, CurrentReplyTo(), null, null, content)));
                if (ComposerMode == ComposerMode.Reply)
                    ResetComposer();
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                ShowError("Error_SendFailed", ex);
            }
        }

        private InputMessageReplyTo? CurrentReplyTo() =>
            ComposerMode == ComposerMode.Reply && ComposerTarget != null
                ? new InputMessageReplyToMessage(0, ComposerTarget.Message.Id, null)
                : null;

        private static InputMessageContent CreateInputContent(SendItem item, FormattedText? caption)
        {
            var file = new InputFileLocal(item.Path);
            switch (item.Kind)
            {
                case MediaKind.Photo:
                    var (width, height) = ImageSize(item.Path);
                    return new InputMessagePhoto(file, null, Array.Empty<int>(), width, height, caption, null, false);
                case MediaKind.Video:
                    // Duration and size are not probed; TDLib/Telegram fill in what they can.
                    return new InputMessageVideo(file, null, Array.Empty<int>(), 0, 0, 0, true, caption, null, false);
                default:
                    return new InputMessageDocument(file, null, false, caption);
            }
        }

        private static (int Width, int Height) ImageSize(string path)
        {
            try
            {
                using var stream = System.IO.File.OpenRead(path);
                var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
                var frame = decoder.Frames[0];
                return (frame.PixelWidth, frame.PixelHeight);
            }
            catch (Exception ex) when (ex is IOException || ex is NotSupportedException || ex is FileFormatException || ex is UnauthorizedAccessException)
            {
                Debug.WriteLine($"[MainViewModel.ImageSize] {path}: {ex.Message}");
                return (0, 0); // e.g. WebP without a codec: TDLib reads the size itself
            }
        }

        #endregion
    }
}
