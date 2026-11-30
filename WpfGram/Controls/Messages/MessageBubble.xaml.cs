using System;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

using Telegram.Td.Api;

using Wpf.Ui.Controls;

using WpfGram.Converters;
using WpfGram.Extensions;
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
        private Border? _bgBorder;

        public MessageBubble()
        {
            InitializeComponent();
            Loaded += (_, _) => AttachToList();
            Unloaded += (_, _) => DetachFromList();
            DataContextChanged += (_, _) =>
            {
                CloseReactionPopup();
                UpdateGrouping();
            };
            // WPF raises ContextMenuOpening only for an element that has a ContextMenu; it is filled there.
            ContextMenu = new ContextMenu();
            ContextMenuOpening += OnContextMenuOpening;
            MouseEnter += OnBubbleMouseEnter;
            MouseLeave += OnBubbleMouseLeave;
            MouseDoubleClick += OnBubbleDoubleClick;
            Unloaded += (_, _) => CloseReactionPopup();
        }
        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();

            ContentBorder = GetTemplateChild(nameof(ContentBorder)) as Border;
            _bgBorder = GetTemplateChild("BgBorder") as Border;
            _body = GetTemplateChild("Body") as Grid;
            _header = GetTemplateChild("Header") as FrameworkElement;
            _reactionsBar = GetTemplateChild("ReactionsBar") as FrameworkElement;
            _footerHost = GetTemplateChild("FooterHost") as Border;
            _footer = GetTemplateChild("Footer") as FrameworkElement;
            if (_footerHost != null)
                _footerHost.SizeChanged += (_, e) => { if (e.WidthChanged) UpdateFooterLayout(); };
            if (_body != null)
                _body.SizeChanged += (_, _) => UpdateBodyClip();

            _message = DataContext as MessageViewModel;
            if (_message != null)
            {
                UpdateContent(_message);
                // Weak: the view model outlives this bubble (virtualization recreates bubbles).
                PropertyChangedEventManager.AddHandler(_message, OnMessageContentChanged, nameof(MessageViewModel.Content));
                PropertyChangedEventManager.AddHandler(_message, OnHasReactionsChanged, nameof(MessageViewModel.HasReactions));
            }
            UpdateFooterLayout();
        }

        private Grid? _body;
        private FrameworkElement? _header;
        private FrameworkElement? _reactionsBar;
        private Border? _footerHost;
        private FrameworkElement? _footer;
        private bool _edgeToEdge;

        private void OnHasReactionsChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (ReferenceEquals(sender, _message))
                UpdateFooterLayout();
        }

        private static BubbleKind KindOf(MessageContent? content) => content switch
        {
            MessageText => BubbleKind.Text,
            MessagePhoto or MessageVideo or MessageAnimation => BubbleKind.Media,
            MessageSticker or MessageAnimatedEmoji or MessageVideoNote => BubbleKind.Sticker,
            MessageDocument or MessageAudio or MessageVoiceNote => BubbleKind.File,
            _ => BubbleKind.Service,
        };

        private static bool HasCaption(MessageContent? content) => !string.IsNullOrEmpty((content switch
        {
            MessagePhoto p => p.Caption,
            MessageVideo v => v.Caption,
            MessageAnimation a => a.Caption,
            MessageDocument d => d.Caption,
            MessageAudio a => a.Caption,
            MessageVoiceNote n => n.Caption,
            _ => null,
        })?.Text);

        /// <summary>
        /// Telegram's arrangement of header, content, reactions and footer (BubbleFooterRules): the footer at the end
        /// of the last line of text or reactions, or on a pill over a picture; a photo or video edge to edge.
        /// </summary>
        private void UpdateFooterLayout()
        {
            if (_message == null || _body == null || _footerHost == null || _footer == null || ContentBorder == null)
                return;

            var content = _message.Content;
            var kind = KindOf(content);
            bool caption = HasCaption(content);
            bool reactions = _message.HasReactions;
            var placement = BubbleFooterRules.Place(kind, caption, reactions);
            _edgeToEdge = BubbleFooterRules.IsEdgeToEdge(kind, ShowBackground);
            bool pill = BubbleFooterRules.UsesPill(placement, ShowBackground);

            // The room the footer needs on the last line: its width and a gap before it.
            double room = _footerHost.ActualWidth > 0 ? _footerHost.ActualWidth + 8 : 0;
            BubbleLayout.SetTrailingSpace(ContentBorder, placement == FooterPlacement.AfterText ? room : 0);
            if (_reactionsBar != null)
                BubbleLayout.SetTrailingSpace(_reactionsBar, placement == FooterPlacement.AfterReactions ? room : 0);

            if (pill)
            {
                _footerHost.SetResourceReference(Border.BackgroundProperty, "WgMediaScrim");
                _footerHost.Padding = new Thickness(7, 1, 7, 2);
                _footer.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "WgOnMedia");
            }
            else
            {
                _footerHost.ClearValue(Border.BackgroundProperty);
                _footerHost.Padding = new Thickness(0);
                _footer.ClearValue(System.Windows.Documents.TextElement.ForegroundProperty); // the template's (outgoing: WgBubbleOutMeta)
            }
            _footerHost.Margin = pill ? new Thickness(0, 0, 6, 6)
                : _edgeToEdge ? new Thickness(0, 0, 12, 8)
                : new Thickness(0);

            // Edge to edge: no bubble padding; the header and reactions keep it themselves (captions: in the content).
            if (_bgBorder != null)
            {
                if (_edgeToEdge)
                    _bgBorder.Padding = new Thickness(0);
                else
                    _bgBorder.ClearValue(Border.PaddingProperty);
            }
            bool header = ShowSenderName || _message.Message?.ReplyTo != null;
            if (_header != null)
                _header.Margin = _edgeToEdge && header ? new Thickness(12, 8, 12, 4) : new Thickness(0);
            if (_reactionsBar != null)
                _reactionsBar.Margin = !_edgeToEdge ? new Thickness(0, 4, 0, 0)
                    : caption ? new Thickness(12, 0, 12, 8)
                    : new Thickness(12, 6, 12, 8);
            UpdateBodyClip();
        }

        private void UpdateBodyClip()
        {
            if (_body == null)
                return;
            _body.Clip = _edgeToEdge && _body.ActualWidth > 0
                ? BubbleLayout.RoundedRect(new Size(_body.ActualWidth, _body.ActualHeight), BubbleCornerRadius)
                : null;
        }

        // UpdateMessageContent: the text/caption bindings follow by themselves; only a different
        // kind of content needs another control.
        private void OnMessageContentChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (sender is not MessageViewModel vm || !ReferenceEquals(vm, _message))
                return;
            if (vm.Content?.GetType() != _contentType)
                UpdateContent(vm);
            UpdateFooterLayout(); // an edit may add or remove the caption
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
            UpdateFooterLayout(); // the sender name above a photo needs padding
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

            // First row: the quick reactions (filled when TDLib answers; hidden if the message takes none).
            if (message.CanReact)
            {
                var picker = new ReactionPicker();
                var host = new System.Windows.Controls.MenuItem { Header = picker, Visibility = Visibility.Collapsed };
                host.SetResourceReference(StyleProperty, "WgMenuHostItem");
                var separator = new Separator { Visibility = Visibility.Collapsed };
                menu.Items.Add(host);
                menu.Items.Add(separator);
                picker.Picked += key =>
                {
                    menu.IsOpen = false;
                    main.ToggleReactionAsync(message, key).Forget();
                };
                LoadPickerAsync().Forget();

                async System.Threading.Tasks.Task LoadPickerAsync()
                {
                    await picker.LoadAsync(main.Reactions, message.Message.ChatId, message.Message.Id);
                    if (picker.HasReactions && menu.IsOpen)
                        host.Visibility = separator.Visibility = Visibility.Visible;
                }
            }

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

        #region Reactions

        // Hovering this long over a message opens the quick-reaction popup; leaving for CloseDelay closes it.
        private static readonly TimeSpan HoverDelay = TimeSpan.FromMilliseconds(650);
        private static readonly TimeSpan CloseDelay = TimeSpan.FromMilliseconds(300);

        private DispatcherTimer? _hoverTimer;
        private DispatcherTimer? _closeTimer;
        private Popup? _reactionPopup;
        private ScrollViewer? _popupScroll;
        private Window? _popupWindow;

        private static MainViewModel? Main()
        {
            try
            {
                return App.GetRequiredService<MainViewModel>();
            }
            catch (InvalidOperationException ex)
            {
                Debug.WriteLine($"[MessageBubble] No MainViewModel: {ex.Message}");
                return null;
            }
        }

        private void ReactionChip_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is ReactionChipViewModel chip && DataContext is MessageViewModel message)
                Main()?.ToggleReactionAsync(message, chip.Key).Forget();
        }

        // Double click toggles the default reaction, except on things that use the click themselves.
        private void OnBubbleDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left || DataContext is not MessageViewModel message || !message.CanReact
                || IsInsideInteractive(e.OriginalSource as DependencyObject))
                return;
            e.Handled = true;
            Main()?.ToggleDefaultReactionAsync(message).Forget();
        }

        private bool IsInsideInteractive(DependencyObject? source)
        {
            for (var d = source; d != null && d != this;
                 d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            {
                if (d is ButtonBase or System.Windows.Documents.Hyperlink or TextBoxBase or RangeBase)
                    return true;
            }
            return false;
        }

        private void OnBubbleMouseEnter(object sender, MouseEventArgs e)
        {
            _closeTimer?.Stop();
            if (_reactionPopup != null || DataContext is not MessageViewModel { CanReact: true })
                return;
            _hoverTimer ??= CreateTimer(HoverDelay, () => OpenReactionPopup().Forget());
            _hoverTimer.Start();
        }

        private void OnBubbleMouseLeave(object sender, MouseEventArgs e)
        {
            _hoverTimer?.Stop();
            ScheduleClose();
        }

        private void ScheduleClose()
        {
            if (_reactionPopup == null)
                return;
            _closeTimer ??= CreateTimer(CloseDelay, () =>
            {
                if (!IsMouseOver && _reactionPopup?.Child?.IsMouseOver != true)
                    CloseReactionPopup();
            });
            _closeTimer.Stop();
            _closeTimer.Start();
        }

        private DispatcherTimer CreateTimer(TimeSpan interval, Action tick)
        {
            var timer = new DispatcherTimer(DispatcherPriority.Input, Dispatcher) { Interval = interval };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                tick();
            };
            return timer;
        }

        /// <summary>The quick-reaction strip above the bubble (left for incoming, right for outgoing).</summary>
        private async System.Threading.Tasks.Task OpenReactionPopup()
        {
            if (DataContext is not MessageViewModel message || !message.CanReact || !IsMouseOver || _bgBorder == null)
                return;
            var main = Main();
            if (main == null)
                return;

            var picker = new ReactionPicker();
            // 12 px margin: room for the shadow inside the transparent popup.
            var surface = new Border { Child = picker, Padding = new Thickness(6, 4, 6, 4), Margin = new Thickness(12) };
            surface.SetResourceReference(StyleProperty, "WgPopupSurface");
            surface.MouseLeave += (_, _) => ScheduleClose();
            surface.MouseEnter += (_, _) => _closeTimer?.Stop();

            bool outgoing = message.Message.IsOutgoing;
            var popup = new Popup
            {
                Child = surface,
                AllowsTransparency = true,
                StaysOpen = true,
                PlacementTarget = _bgBorder,
                Placement = PlacementMode.Custom,
                // Above the bubble, aligned with its left (incoming) or right (outgoing) edge, the shadow margin
                // taken off; below it when there is no room above.
                CustomPopupPlacementCallback = (popupSize, targetSize, _) =>
                {
                    double x = outgoing ? targetSize.Width - popupSize.Width + 12 : -12;
                    return new[]
                    {
                        new CustomPopupPlacement(new System.Windows.Point(x, -popupSize.Height + 8), PopupPrimaryAxis.Horizontal),
                        new CustomPopupPlacement(new System.Windows.Point(x, targetSize.Height - 8), PopupPrimaryAxis.Horizontal),
                    };
                },
            };
            picker.Picked += key =>
            {
                CloseReactionPopup();
                main.ToggleReactionAsync(message, key).Forget();
            };
            // "More" makes the popup taller: place it again so it still ends at the bubble.
            picker.SizeMayChange += () => Dispatcher.InvokeAsync(() =>
            {
                popup.HorizontalOffset += 0.01;
                popup.HorizontalOffset -= 0.01;
            }, DispatcherPriority.Loaded);

            CloseReactionPopup();
            _reactionPopup = popup;
            await picker.LoadAsync(main.Reactions, message.Message.ChatId, message.Message.Id);
            // The mouse left meanwhile, another message took the bubble, or the message takes no reactions.
            if (!ReferenceEquals(_reactionPopup, popup) || !picker.HasReactions || !ReferenceEquals(DataContext, message) || !IsMouseOver)
            {
                if (ReferenceEquals(_reactionPopup, popup))
                    _reactionPopup = null;
                return;
            }

            popup.IsOpen = true;
            // Scrolling the list or leaving the window would leave the popup floating over another message.
            _popupScroll = FindAncestor<ScrollViewer>(this);
            if (_popupScroll != null)
                _popupScroll.ScrollChanged += OnListScrolled;
            _popupWindow = Window.GetWindow(this);
            if (_popupWindow != null)
                _popupWindow.Deactivated += OnWindowDeactivated;
        }

        private void OnListScrolled(object sender, ScrollChangedEventArgs e)
        {
            if (e.VerticalChange != 0)
                CloseReactionPopup();
        }

        private void OnWindowDeactivated(object? sender, EventArgs e) => CloseReactionPopup();

        private void CloseReactionPopup()
        {
            _hoverTimer?.Stop();
            _closeTimer?.Stop();
            if (_popupScroll != null)
                _popupScroll.ScrollChanged -= OnListScrolled;
            if (_popupWindow != null)
                _popupWindow.Deactivated -= OnWindowDeactivated;
            _popupScroll = null;
            _popupWindow = null;
            if (_reactionPopup != null)
            {
                _reactionPopup.IsOpen = false;
                _reactionPopup.Child = null;
                _reactionPopup = null;
            }
        }

        private static T? FindAncestor<T>(DependencyObject start) where T : DependencyObject
        {
            for (var d = VisualTreeHelper.GetParent(start); d != null; d = VisualTreeHelper.GetParent(d))
            {
                if (d is T found)
                    return found;
            }
            return null;
        }

        #endregion
    }
}
