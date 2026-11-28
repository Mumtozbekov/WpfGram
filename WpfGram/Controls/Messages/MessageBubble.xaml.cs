using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

using Telegram.Td.Api;

using Wpf.Ui.Controls;

using WpfGram.ViewModels;

namespace WpfGram.Controls
{
    /// <summary>
    /// Логика взаимодействия для MessageBubble.xaml
    /// </summary>
    public partial class MessageBubble : UserControl
    {
        private Border ContentBorder;
        private MessageViewModel _message;
        private Type? _contentType;

        public bool ShowBackground
        {
            get { return (bool)GetValue(ShowBackgroundProperty); }
            set { SetValue(ShowBackgroundProperty, value); }
        }

        // Using a DependencyProperty as the backing store for ShowBackground.  This enables animation, styling, binding, etc...
        public static readonly DependencyProperty ShowBackgroundProperty =
            DependencyProperty.Register("ShowBackground", typeof(bool), typeof(MessageBubble), new PropertyMetadata(true));
        public bool ShowPhoto
        {
            get { return (bool)GetValue(ShowPhotoProperty); }
            set { SetValue(ShowPhotoProperty, value); }
        }

        // Using a DependencyProperty as the backing store for ShowPhoto.  This enables animation, styling, binding, etc...
        public static readonly DependencyProperty ShowPhotoProperty =
            DependencyProperty.Register("ShowPhoto", typeof(bool), typeof(MessageBubble), new PropertyMetadata(false));

        /// <summary>Time and send state under the content; off for service messages.</summary>
        public bool ShowFooter
        {
            get { return (bool)GetValue(ShowFooterProperty); }
            set { SetValue(ShowFooterProperty, value); }
        }

        public static readonly DependencyProperty ShowFooterProperty =
            DependencyProperty.Register("ShowFooter", typeof(bool), typeof(MessageBubble), new PropertyMetadata(true));

        public MessageBubble()
        {
            InitializeComponent();
            // WPF raises ContextMenuOpening only for an element that has a ContextMenu; it is filled there.
            ContextMenu = new ContextMenu();
            ContextMenuOpening += OnContextMenuOpening;
        }
        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();

            ContentBorder = GetTemplateChild(nameof(ContentBorder)) as Border;

            _message = DataContext as MessageViewModel;
            if (_message != null)
            {
                UpdateContent(_message);
                // Weak: the view model outlives this bubble (virtualization recreates bubbles).
                PropertyChangedEventManager.AddHandler(_message, OnMessageContentChanged, nameof(MessageViewModel.Content));
            }
        }

        // UpdateMessageContent: the text/caption bindings follow by themselves; only a different
        // kind of content needs another control.
        private void OnMessageContentChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (sender is MessageViewModel vm && ReferenceEquals(vm, _message) && vm.Content?.GetType() != _contentType)
                UpdateContent(vm);
        }

        private void UpdateContent(MessageViewModel message)
        {
            _contentType = message.Content?.GetType();
            switch (message.Content)
            {
                case MessageText:
                    ContentBorder.Child = new TextMessageContent(message);
                    return;
                case MessagePhoto:
                    ContentBorder.Child = new PhotoMessageContent(message);
                    break;
                case MessageVoiceNote:
                    ContentBorder.Child = new VoiceNoteMessageContent(message);
                    break;
                case MessageDocument:
                case MessageAudio:
                    ContentBorder.Child = new DocumentMessageContent(message);
                    break;
                case MessageVideo:
                case MessageAnimation:
                    ContentBorder.Child = new VideoMessageContent(message);
                    break;
                case MessageVideoNote:
                    ShowBackground = false; // a bare circle, like stickers
                    ContentBorder.Child = new VideoMessageContent(message);
                    break;
                case MessageAnimatedEmoji:
                case MessageSticker:
                    {
                        ShowBackground = false;
                        ContentBorder.MaxWidth = 414;
                        if ((message.Content is MessageSticker stick && stick.Sticker.Format is StickerFormatTgs) || message.Content is MessageAnimatedEmoji)
                            ContentBorder.Child = new AnimatedStickerView()
                            {
                                DataContext = message.Message,
                                HorizontalContentAlignment = HorizontalAlignment.Left,
                                VerticalContentAlignment = VerticalAlignment.Bottom
                            };
                        else
                            ContentBorder.Child = new StickerMessageContent(message);
                    }
                    break;
                case MessageChatAddMembers:
                case MessageChatJoinByLink:
                case MessageChatJoinByRequest:
                case MessageChatDeleteMember:
                case MessageChatDeletePhoto:
                case MessageChatSetBackground:
                case MessageChatChangeTitle:
                    ShowBackground = false;
                    ShowPhoto = false;
                    ShowFooter = false;
                    HorizontalAlignment = HorizontalAlignment.Center;
                    ContentBorder.Child = new ChatUpdatesMessageContent(message);
                    break;
                    //case MessagePhoto:
                    //    return element.FindResource("photoMessage") as DataTemplate;
                    //default:
                    //    return element.FindResource("unsupportedMessage") as DataTemplate;
            }
        }

        // Built when opened, so the items follow the message's current state (pending -> sent, edited...).
        private void OnContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            if (DataContext is not MessageViewModel message)
            {
                e.Handled = true;
                return;
            }

            MainViewModel main;
            try
            {
                main = App.GetRequiredService<MainViewModel>();
            }
            catch (InvalidOperationException ex)
            {
                Debug.WriteLine($"[MessageBubble] No MainViewModel: {ex.Message}");
                e.Handled = true;
                return;
            }

            FillContextMenu(ContextMenu, message, main);
            if (ContextMenu.Items.Count == 0)
                e.Handled = true; // nothing to offer: do not open an empty menu
        }

        private static void FillContextMenu(ContextMenu menu, MessageViewModel message, MainViewModel main)
        {
            var actions = message.Actions;
            menu.Items.Clear();

            void Add(MessageActions action, string header, SymbolRegular icon, ICommand command)
            {
                if (!actions.HasFlag(action))
                    return;
                menu.Items.Add(new System.Windows.Controls.MenuItem
                {
                    Header = header,
                    Icon = new SymbolIcon { Symbol = icon },
                    Command = command,
                    CommandParameter = message,
                });
            }

            Add(MessageActions.Resend, WpfGram.Localization.L.Tr("Action_Resend"), SymbolRegular.ArrowClockwise20, main.ResendCommand);
            Add(MessageActions.Reply, WpfGram.Localization.L.Tr("Action_Reply"), SymbolRegular.ArrowReply20, main.ReplyCommand);
            Add(MessageActions.Edit, WpfGram.Localization.L.Tr("Action_Edit"), SymbolRegular.Edit20, main.EditCommand);
            Add(MessageActions.CopyText, WpfGram.Localization.L.Tr("Action_CopyText"), SymbolRegular.Copy20, main.CopyTextCommand);
            Add(MessageActions.CopyLink, WpfGram.Localization.L.Tr("Action_CopyLink"), SymbolRegular.Link20, main.CopyLinkCommand);
            Add(MessageActions.Forward, WpfGram.Localization.L.Tr("Action_Forward"), SymbolRegular.ArrowForward20, main.ForwardCommand);
            if (actions.HasFlag(MessageActions.Delete) && menu.Items.Count > 0)
                menu.Items.Add(new Separator());
            Add(MessageActions.Delete, WpfGram.Localization.L.Tr("Action_Delete"), SymbolRegular.Delete20, main.DeleteCommand);
        }
    }
}
