using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

using Wpf.Ui;
using Wpf.Ui.Controls;

using WpfGram.Controls;
using WpfGram.ViewModels;

namespace WpfGram.Services
{
    /// <summary>The message dialogs (delete, forward), shown as WPF-UI ContentDialogs in the main window.</summary>
    public sealed class MessageDialogs
    {
        private readonly IContentDialogService _dialogs;

        public MessageDialogs(IContentDialogService dialogs)
        {
            _dialogs = dialogs;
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
                Text = "Xabarni o'chirmoqchimisiz?",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 12),
            });

            RadioButton? forMe = null, forEveryone = null;
            if (scopes.Count > 1)
            {
                panel.Children.Add(new System.Windows.Controls.TextBlock { Text = "Kimdan o'chirish:", Margin = new Thickness(0, 0, 0, 6) });
                forMe = new RadioButton { Content = "Faqat o'zim uchun", GroupName = "DeleteScope", IsChecked = scopes[0] == DeleteScope.ForMe, Margin = new Thickness(0, 0, 0, 4) };
                forEveryone = new RadioButton { Content = "Hamma uchun", GroupName = "DeleteScope", IsChecked = scopes[0] == DeleteScope.ForEveryone };
                panel.Children.Add(forMe);
                panel.Children.Add(forEveryone);
            }
            else
            {
                panel.Children.Add(new System.Windows.Controls.TextBlock
                {
                    Text = scopes[0] == DeleteScope.ForEveryone ? "Xabar hamma uchun o'chiriladi." : "Xabar faqat siz uchun o'chiriladi.",
                    Opacity = 0.7,
                });
            }

            var dialog = new ContentDialog(_dialogs.GetContentPresenter())
            {
                Title = "Xabarni o'chirish",
                Content = panel,
                PrimaryButtonText = "O'chirish",
                PrimaryButtonAppearance = ControlAppearance.Danger,
                CloseButtonText = "Bekor qilish",
                DefaultButton = ContentDialogButton.Primary,
            };

            if (await dialog.ShowAsync(CancellationToken.None) != ContentDialogResult.Primary)
                return null;

            if (scopes.Count == 1)
                return scopes[0];
            return forEveryone?.IsChecked == true ? DeleteScope.ForEveryone : DeleteScope.ForMe;
        }

        /// <summary>Lets the user pick the chat to forward to. Returns its id, or null if cancelled.</summary>
        public async Task<long?> PickForwardTargetAsync(IReadOnlyList<ForwardTarget> chats)
        {
            var picker = new ForwardChatPicker(chats);
            var dialog = new ContentDialog(_dialogs.GetContentPresenter())
            {
                Title = "Kimga yuborish",
                Content = picker,
                PrimaryButtonText = "Yuborish",
                IsPrimaryButtonEnabled = false,
                CloseButtonText = "Bekor qilish",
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
