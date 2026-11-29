using System;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

using Telegram.Td.Api;

using Wpf.Ui.Controls;

using WpfGram.Converters;
using WpfGram.Utils;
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

        // --- Grouping with the neighbouring messages (computed by UpdateGrouping) ---

        /// <summary>Incoming message in a group: the 40 px avatar column is kept, so the bubbles line up.</summary>
        public bool ShowAvatarSlot
        {
            get => (bool)GetValue(ShowAvatarSlotProperty);
            set => SetValue(ShowAvatarSlotProperty, value);
        }

        public static readonly DependencyProperty ShowAvatarSlotProperty =
            DependencyProperty.Register(nameof(ShowAvatarSlot), typeof(bool), typeof(MessageBubble), new PropertyMetadata(false));

        /// <summary>Sender name above the text: first message of a group's run from one sender.</summary>
        public bool ShowSenderName
        {
            get => (bool)GetValue(ShowSenderNameProperty);
            set => SetValue(ShowSenderNameProperty, value);
        }

        public static readonly DependencyProperty ShowSenderNameProperty =
            DependencyProperty.Register(nameof(ShowSenderName), typeof(bool), typeof(MessageBubble), new PropertyMetadata(false));

        /// <summary>A date separator above this message (first message of a day).</summary>
        public bool StartsDay
        {
            get => (bool)GetValue(StartsDayProperty);
            set => SetValue(StartsDayProperty, value);
        }

        public static readonly DependencyProperty StartsDayProperty =
            DependencyProperty.Register(nameof(StartsDay), typeof(bool), typeof(MessageBubble), new PropertyMetadata(false));

        /// <summary>Incoming 14,14,14,4 (a continuation: 4,14,14,14); outgoing 14,14,4,14.</summary>
        public CornerRadius BubbleCornerRadius
        {
            get => (CornerRadius)GetValue(BubbleCornerRadiusProperty);
            set => SetValue(BubbleCornerRadiusProperty, value);
        }

        public static readonly DependencyProperty BubbleCornerRadiusProperty =
            DependencyProperty.Register(nameof(BubbleCornerRadius), typeof(CornerRadius), typeof(MessageBubble),
                new PropertyMetadata(new CornerRadius(14, 14, 14, 4)));

        /// <summary>6 px above a new group, 3 px between messages of one group.</summary>
        public Thickness GroupSpacing
        {
            get => (Thickness)GetValue(GroupSpacingProperty);
            set => SetValue(GroupSpacingProperty, value);
        }

        public static readonly DependencyProperty GroupSpacingProperty =
            DependencyProperty.Register(nameof(GroupSpacing), typeof(Thickness), typeof(MessageBubble),
                new PropertyMetadata(new Thickness(0, 6, 0, 0)));

        private static readonly CornerRadius IncomingFirst = new(14, 14, 14, 4);
        private static readonly CornerRadius IncomingContinued = new(4, 14, 14, 14);
        private static readonly CornerRadius Outgoing = new(14, 14, 4, 14);

        private ItemsControl? _list;
        private bool _groupingQueued;

        public MessageBubble()
        {
            InitializeComponent();
            Loaded += (_, _) => AttachToList();
            Unloaded += (_, _) => DetachFromList();
            DataContextChanged += (_, _) => UpdateGrouping();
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

        // The list holding this bubble: a message added or removed next to it changes its grouping.
        private void AttachToList()
        {
            DetachFromList();
            var container = ItemsControl.ContainerFromElement(null, this);
            _list = container != null ? ItemsControl.ItemsControlFromItemContainer(container) : null;
            if (_list != null)
                CollectionChangedEventManager.AddHandler(_list.Items, OnListChanged);
            UpdateGrouping();
        }

        private void DetachFromList()
        {
            if (_list != null)
                CollectionChangedEventManager.RemoveHandler(_list.Items, OnListChanged);
            _list = null;
        }

        private void OnListChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (_groupingQueued)
                return;
            _groupingQueued = true; // a page of history arrives as many single inserts
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                _groupingQueued = false;
                UpdateGrouping();
            });
        }

        private static GroupFacts Facts(MessageViewModel vm)
        {
            var message = vm.Message;
            long sender = message?.SenderId switch
            {
                MessageSenderUser user => user.UserId,
                MessageSenderChat chat => chat.ChatId,
                _ => 0,
            };
            var date = DateTimeOffset.FromUnixTimeSeconds(message?.Date ?? 0).LocalDateTime;
            return new GroupFacts(sender, message?.IsOutgoing == true, vm.IsServiceMessage, date);
        }

        /// <summary>Name, avatar, corners and spacing from the messages above and below (newest first in the list).</summary>
        private void UpdateGrouping()
        {
            if (DataContext is not MessageViewModel vm || vm.Message == null)
                return;

            var position = GroupPosition.Single with { StartsDay = true };
            if (_list != null)
            {
                var items = _list.Items;
                int index = items.IndexOf(vm);
                if (index >= 0)
                {
                    GroupFacts? older = index + 1 < items.Count && items[index + 1] is MessageViewModel o ? Facts(o) : null;
                    GroupFacts? newer = index > 0 && items[index - 1] is MessageViewModel n ? Facts(n) : null;
                    position = MessageGrouping.Compute(older, Facts(vm), newer);
                }
            }

            bool outgoing = vm.Message.IsOutgoing;
            bool service = vm.IsServiceMessage;
            bool inGroupChat = !outgoing && !service && IsGroupChatConverter.IsGroup(vm.Chat);

            StartsDay = position.StartsDay;
            ShowAvatarSlot = inGroupChat;
            ShowPhoto = inGroupChat && position.IsLast;
            ShowSenderName = inGroupChat && position.IsFirst;
            BubbleCornerRadius = outgoing ? Outgoing : position.IsFirst ? IncomingFirst : IncomingContinued;
            GroupSpacing = new Thickness(0, position.IsFirst ? 6 : 3, 0, 0);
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
