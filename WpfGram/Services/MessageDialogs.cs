using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

using Wpf.Ui;
using Wpf.Ui.Controls;

using WpfGram.Controls;
using WpfGram.Localization;
using WpfGram.ViewModels;

namespace WpfGram.Services
{
    /// <summary>The send dialog's answer: photos/videos as media (else everything as files), and the caption.</summary>
    public sealed record SendFilesChoice(bool AsMedia, string Caption);

    /// <summary>The app's dialogs (delete, forward, confirmations), shown as WPF-UI ContentDialogs in the main window.</summary>
    public sealed class MessageDialogs
    {
        private readonly IContentDialogService _dialogs;

        public MessageDialogs(IContentDialogService dialogs)
        {
            _dialogs = dialogs;
        }

        /// <summary>
        /// A yes/no question. <paramref name="danger"/> paints the confirm button red (deleting, logging out).
        /// True if confirmed.
        /// </summary>
        public async Task<bool> ConfirmAsync(string title, string text, string confirmText, bool danger = false)
        {
            var dialog = new ContentDialog(_dialogs.GetContentPresenter())
            {
                Title = title,
                Content = new System.Windows.Controls.TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 },
                PrimaryButtonText = confirmText,
                PrimaryButtonAppearance = danger ? ControlAppearance.Danger : ControlAppearance.Primary,
                CloseButtonText = L.Tr("Common_Cancel"),
                DefaultButton = danger ? ContentDialogButton.Close : ContentDialogButton.Primary,
            };
            return await dialog.ShowAsync(CancellationToken.None) == ContentDialogResult.Primary;
        }

        /// <summary>
        /// Asks whether to delete the message and for whom. Returns the chosen scope, or null if cancelled.
        /// "For everyone" is offered only when TDLib allows it (CanBeDeletedForAllUsers).
        /// </summary>
        public async Task<DeleteScope?> AskDeleteAsync(IReadOnlyList<DeleteScope> scopes)
        {
            if (scopes.Count == 0)
                return null;

            var panel = new StackPanel { MinWidth = 300 };
            panel.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = L.Tr("Delete_Question"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 12),
            });

            RadioButton? forMe = null, forEveryone = null;
            if (scopes.Count > 1)
            {
                panel.Children.Add(new System.Windows.Controls.TextBlock { Text = L.Tr("Delete_For"), Margin = new Thickness(0, 0, 0, 6) });
                forMe = new RadioButton { Content = L.Tr("Delete_ForMe"), GroupName = "DeleteScope", IsChecked = scopes[0] == DeleteScope.ForMe, Margin = new Thickness(0, 0, 0, 4) };
                forEveryone = new RadioButton { Content = L.Tr("Delete_ForEveryone"), GroupName = "DeleteScope", IsChecked = scopes[0] == DeleteScope.ForEveryone };
                panel.Children.Add(forMe);
                panel.Children.Add(forEveryone);
            }
            else
            {
                panel.Children.Add(new System.Windows.Controls.TextBlock
                {
                    Text = scopes[0] == DeleteScope.ForEveryone ? L.Tr("Delete_WillForEveryone") : L.Tr("Delete_WillForMe"),
                    Opacity = 0.7,
                });
            }

            var dialog = new ContentDialog(_dialogs.GetContentPresenter())
            {
                Title = L.Tr("Delete_Title"),
                Content = panel,
                PrimaryButtonText = L.Tr("Common_Delete"),
                PrimaryButtonAppearance = ControlAppearance.Danger,
                CloseButtonText = L.Tr("Common_Cancel"),
                DefaultButton = ContentDialogButton.Primary,
            };

            if (await dialog.ShowAsync(CancellationToken.None) != ContentDialogResult.Primary)
                return null;

            if (scopes.Count == 1)
                return scopes[0];
            return forEveryone?.IsChecked == true ? DeleteScope.ForEveryone : DeleteScope.ForMe;
        }

        /// <summary>Warning before opening a file that can run code. True if the user still wants to open it.</summary>
        public async Task<bool> ConfirmOpenDangerousAsync(string fileName)
        {
            var panel = new StackPanel { MaxWidth = 420 };
            panel.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = fileName,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8),
            });
            panel.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = L.Tr("Danger_Text"),
                TextWrapping = TextWrapping.Wrap,
            });

            var dialog = new ContentDialog(_dialogs.GetContentPresenter())
            {
                Title = L.Tr("Danger_Title"),
                Content = panel,
                PrimaryButtonText = L.Tr("Danger_OpenAnyway"),
                PrimaryButtonAppearance = ControlAppearance.Danger,
                CloseButtonText = L.Tr("Common_Cancel"),
                DefaultButton = ContentDialogButton.Close,
            };
            return await dialog.ShowAsync(CancellationToken.None) == ContentDialogResult.Primary;
        }

        /// <summary>
        /// Shows the files about to be sent, with "as photo / as file" when there are photos or videos,
        /// and a caption box. Returns the choice, or null if cancelled.
        /// </summary>
        public async Task<SendFilesChoice?> AskSendFilesAsync(IReadOnlyList<string> paths)
        {
            if (paths.Count == 0)
                return null;

            bool hasMedia = paths.Any(p => Media.MediaFiles.KindOf(p) != Media.MediaKind.Document);
            var panel = new StackPanel { Width = 380 };

            var previews = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            foreach (string path in paths.Take(12))
                previews.Children.Add(CreatePreview(path));
            if (paths.Count > 12)
                previews.Children.Add(new System.Windows.Controls.TextBlock { Text = $"+{paths.Count - 12}", Margin = new Thickness(6), VerticalAlignment = VerticalAlignment.Center });
            panel.Children.Add(new ScrollViewer { Content = previews, MaxHeight = 260, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

            RadioButton? asMedia = null;
            if (hasMedia)
            {
                asMedia = new RadioButton { Content = L.Tr("SendFiles_AsMedia"), GroupName = "SendAs", IsChecked = true, Margin = new Thickness(0, 4, 0, 2) };
                panel.Children.Add(asMedia);
                panel.Children.Add(new RadioButton { Content = L.Tr("SendFiles_AsFile"), GroupName = "SendAs", Margin = new Thickness(0, 0, 0, 8) });
            }

            var caption = new Wpf.Ui.Controls.TextBox
            {
                PlaceholderText = L.Tr("SendFiles_Caption"),
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                MaxHeight = 120,
            };
            panel.Children.Add(caption);

            var dialog = new ContentDialog(_dialogs.GetContentPresenter())
            {
                Title = L.Plural("SendFiles_Title", paths.Count),
                Content = panel,
                PrimaryButtonText = L.Tr("Common_Send"),
                CloseButtonText = L.Tr("Common_Cancel"),
                DefaultButton = ContentDialogButton.Primary,
            };
            caption.Loaded += (_, _) => caption.Focus();

            if (await dialog.ShowAsync(CancellationToken.None) != ContentDialogResult.Primary)
                return null;
            return new SendFilesChoice(asMedia?.IsChecked != false && hasMedia, caption.Text ?? string.Empty);
        }

        private static FrameworkElement CreatePreview(string path)
        {
            if (Media.MediaFiles.KindOf(path) == Media.MediaKind.Photo)
            {
                try
                {
                    var bitmap = new System.Windows.Media.Imaging.BitmapImage();
                    bitmap.BeginInit();
                    bitmap.UriSource = new System.Uri(path);
                    bitmap.DecodePixelWidth = 160;
                    bitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; // do not keep the file open
                    bitmap.EndInit();
                    return new Border
                    {
                        Width = 84,
                        Height = 84,
                        Margin = new Thickness(3),
                        CornerRadius = new CornerRadius(4),
                        ClipToBounds = true,
                        Child = new System.Windows.Controls.Image { Source = bitmap, Stretch = System.Windows.Media.Stretch.UniformToFill },
                        ToolTip = System.IO.Path.GetFileName(path),
                    };
                }
                catch (System.Exception ex) when (ex is System.IO.IOException || ex is System.NotSupportedException || ex is System.UriFormatException)
                {
                    // Not decodable: shown as a file below.
                }
            }

            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(3), Width = 360 };
            row.Children.Add(new SymbolIcon
            {
                Symbol = Media.MediaFiles.KindOf(path) == Media.MediaKind.Video ? SymbolRegular.Video24 : SymbolRegular.Document24,
                FontSize = 22,
                Margin = new Thickness(0, 0, 8, 0),
            });
            long size = 0;
            try { size = new System.IO.FileInfo(path).Length; } catch (System.IO.IOException) { }
            row.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = $"{System.IO.Path.GetFileName(path)}  ·  {Media.MediaFiles.FormatSize(size)}",
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                MaxWidth = 320,
            });
            return row;
        }

        /// <summary>Lets the user pick the chat to forward to. Returns its id, or null if cancelled.</summary>
        public async Task<long?> PickForwardTargetAsync(IReadOnlyList<ForwardTarget> chats)
        {
            var picker = new ForwardChatPicker(chats);
            var dialog = new ContentDialog(_dialogs.GetContentPresenter())
            {
                Title = L.Tr("Forward_Title"),
                Content = picker,
                PrimaryButtonText = L.Tr("Action_Forward"),
                IsPrimaryButtonEnabled = false,
                CloseButtonText = L.Tr("Common_Cancel"),
                DefaultButton = ContentDialogButton.Primary,
            };
            picker.SelectionChanged += target => dialog.IsPrimaryButtonEnabled = target != null;
            picker.Chosen += _ => dialog.Hide(ContentDialogResult.Primary);

            if (await dialog.ShowAsync(CancellationToken.None) != ContentDialogResult.Primary)
                return null;
            return picker.Selected?.ChatId;
        }
    }
}
