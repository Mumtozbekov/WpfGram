using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using WpfGram.Converters;
using WpfGram.Extensions;
using WpfGram.Localization;
using WpfGram.Media;
using WpfGram.Services;
using WpfGram.Services.Telegram;

using TdApi = Telegram.Td.Api;

namespace WpfGram.ViewModels
{
    /// <summary>
    /// The info panel on the right of the conversation (the PanelRight button in the chat header):
    /// profile of a private chat, group or channel, with members and shared media.
    /// </summary>
    /// <remarks>
    /// Shows the selected chat while open. Everything is loaded again when the chat changes; answers
    /// for a chat that is no longer shown are dropped (<see cref="_version"/>). UI thread only, except
    /// the store events, which are marshalled to the dispatcher.
    /// </remarks>
    public sealed partial class InfoPanelViewModel : ObservableObject
    {
        private const int MediaPageSize = 30;
        private const int MemberPageSize = 50;
        // "Forever" for SetChatNotificationSettings; TDLib caps it at its own maximum.
        private const int MuteForever = int.MaxValue;

        private readonly ITelegramClient _client;
        private readonly UserStore _users;
        private readonly FileStore _files;
        private readonly MessageDialogs _dialogs;

        // Bumped on every chat change; a load that started for another chat stops after its next await.
        private int _version;
        private long _loadedChatId;
        private long _userId;
        private long _supergroupId;
        private int _memberOffset;
        private readonly Dictionary<ChatInfoTab, long> _nextFromMessageId = new();
        private readonly HashSet<ChatInfoTab> _loadedTabs = new();
        private bool _isLoadingTab;

        /// <summary>The user asked for a chat to be opened (a member, the linked chat).</summary>
        public event Action<long>? OpenChatRequested;
        /// <summary>A shared item was clicked: show that message in the open chat.</summary>
        public event Action<long>? OpenMessageRequested;
        /// <summary>"Search" button: the in-chat search of the open chat.</summary>
        public event Action? SearchRequested;
        /// <summary>"Message" button: focus the input of the open chat.</summary>
        public event Action? ComposeRequested;

        public InfoPanelViewModel(ITelegramClient client, UserStore users, ChatStore chats, FileStore files, MessageDialogs dialogs)
        {
            _client = client;
            _users = users;
            _files = files;
            _dialogs = dialogs;

            users.UserUpdated += user => OnUi(() => OnUserUpdated(user));
            chats.ChatChanged += (chatId, kind) => OnUi(() =>
            {
                if (Chat != null && Chat.Chat.Id == chatId && kind == ChatChangeKind.NotificationSettings)
                    RefreshMuted();
            });
            LocalizationService.Instance.LanguageChanged += () =>
            {
                if (Chat != null && IsShown)
                    RefreshTexts();
            };
        }

        private static void OnUi(Action action) => Application.Current?.Dispatcher.InvokeAsync(action);

        #region State

        /// <summary>The toggle in the chat header. Kept when switching chats.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsShown))]
        private bool _isOpen;

        /// <summary>The chat shown (the selected chat), or null.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsShown))]
        private ChatViewModel? _chat;

        public bool IsShown => IsOpen && Chat != null;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(Title), nameof(IsUser), nameof(IsGroup), nameof(IsChannel), nameof(IsGroupOrChannel), nameof(HasMembersTab))]
        private ChatInfoKind _kind;

        public bool IsUser => Kind == ChatInfoKind.User;
        public bool IsGroup => Kind == ChatInfoKind.Group;
        public bool IsChannel => Kind == ChatInfoKind.Channel;
        public bool IsGroupOrChannel => Kind != ChatInfoKind.User;

        /// <summary>Panel header: "User info", "Group info" or "Channel info".</summary>
        public string Title => Kind switch
        {
            ChatInfoKind.Group => L.Tr("Info_TitleGroup"),
            ChatInfoKind.Channel => L.Tr("Info_TitleChannel"),
            _ => L.Tr("Info_TitleUser"),
        };

        /// <summary>Big avatar (the chat's big photo, or the small one until it is downloaded).</summary>
        [ObservableProperty]
        private string? _photoPath;

        /// <summary>"online" / "last seen ..." / "1 248 members" / "12 540 subscribers".</summary>
        [ObservableProperty]
        private string _subtitle = string.Empty;

        [ObservableProperty]
        private bool _isSubtitleAccent;

        [ObservableProperty]
        private string? _phone;
        [ObservableProperty]
        private string? _username;
        [ObservableProperty]
        private string? _bio;
        [ObservableProperty]
        private string? _description;
        /// <summary>"t.me/name" or the primary invite link.</summary>
        [ObservableProperty]
        private string? _link;
        [ObservableProperty]
        private string? _linkedChatTitle;
        private long _linkedChatId;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(NotificationsEnabled), nameof(NotificationsText), nameof(MuteButtonText))]
        private bool _isMuted;

        /// <summary>The switch in the panel (two-way): turning it off mutes the chat forever.</summary>
        public bool NotificationsEnabled
        {
            get => !IsMuted;
            set
            {
                if (value == !IsMuted)
                    return;
                SetMutedAsync(!value).Forget();
            }
        }

        public string NotificationsText => L.Tr(IsMuted ? "Info_NotificationsOff" : "Info_NotificationsOn");
        public string MuteButtonText => L.Tr(IsMuted ? "Info_Unmute" : "Info_Mute");

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(BlockText))]
        private bool _isBlocked;
        public string BlockText => L.Tr(IsBlocked ? "Info_Unblock" : "Info_Block");

        /// <summary>Not for Saved Messages, deleted accounts or support: TDLib refuses there.</summary>
        [ObservableProperty]
        private bool _canBlock;

        /// <summary>A group or channel the user is a member of.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(LeaveText))]
        private bool _canLeave;
        public string LeaveText => L.Tr(IsChannel ? "Info_LeaveChannel" : "Info_LeaveGroup");

        [ObservableProperty]
        private bool _isLoading;

        #endregion

        #region Tabs

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsMembersTab), nameof(IsMediaTab), nameof(IsFilesTab), nameof(IsLinksTab), nameof(IsVoiceTab),
            nameof(IsCurrentTabEmpty), nameof(HasMoreInTab))]
        private ChatInfoTab _selectedTab = ChatInfoTab.Media;

        // Two-way for the RadioButtons: checking one selects its tab.
        public bool IsMembersTab { get => SelectedTab == ChatInfoTab.Members; set { if (value) SelectTab(ChatInfoTab.Members); } }
        public bool IsMediaTab { get => SelectedTab == ChatInfoTab.Media; set { if (value) SelectTab(ChatInfoTab.Media); } }
        public bool IsFilesTab { get => SelectedTab == ChatInfoTab.Files; set { if (value) SelectTab(ChatInfoTab.Files); } }
        public bool IsLinksTab { get => SelectedTab == ChatInfoTab.Links; set { if (value) SelectTab(ChatInfoTab.Links); } }
        public bool IsVoiceTab { get => SelectedTab == ChatInfoTab.Voice; set { if (value) SelectTab(ChatInfoTab.Voice); } }

        /// <summary>Groups whose member list we may read (basic groups, supergroups with CanGetMembers).</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasMembersTab))]
        private bool _canShowMembers;
        public bool HasMembersTab => IsGroup && CanShowMembers;

        [ObservableProperty]
        private int _memberCount;
        [ObservableProperty]
        private int _mediaCount;
        [ObservableProperty]
        private int _fileCount;
        [ObservableProperty]
        private int _linkCount;
        [ObservableProperty]
        private int _voiceCount;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasMoreInTab))]
        private bool _hasMoreMembers;

        public ObservableCollection<InfoMemberViewModel> Members { get; } = new();
        public ObservableCollection<InfoMediaItem> MediaItems { get; } = new();
        public ObservableCollection<InfoListItem> FileItems { get; } = new();
        public ObservableCollection<InfoListItem> LinkItems { get; } = new();
        public ObservableCollection<InfoListItem> VoiceItems { get; } = new();

        public bool IsCurrentTabEmpty => !IsLoading && SelectedTab switch
        {
            ChatInfoTab.Members => Members.Count == 0,
            ChatInfoTab.Media => MediaItems.Count == 0,
            ChatInfoTab.Files => FileItems.Count == 0,
            ChatInfoTab.Links => LinkItems.Count == 0,
            _ => VoiceItems.Count == 0,
        };

        public bool HasMoreInTab => SelectedTab == ChatInfoTab.Members
            ? HasMoreMembers
            : _nextFromMessageId.TryGetValue(SelectedTab, out long next) && next != 0;

        partial void OnIsLoadingChanged(bool value) => OnPropertyChanged(nameof(IsCurrentTabEmpty));

        private void SelectTab(ChatInfoTab tab)
        {
            if (SelectedTab == tab)
                return;
            SelectedTab = tab;
            if (!_loadedTabs.Contains(tab))
                LoadTabAsync(tab, _version).Forget();
        }

        #endregion

        #region Opening

        [RelayCommand]
        private void Toggle() => IsOpen = !IsOpen;

        [RelayCommand]
        private void Close() => IsOpen = false;

        partial void OnIsOpenChanged(bool value)
        {
            if (value && Chat != null && _loadedChatId != Chat.Chat.Id)
                LoadAsync(Chat).Forget();
        }

        /// <summary>The selected chat changed (MainViewModel). Loads it now if the panel is open.</summary>
        public void SetChat(ChatViewModel? chat)
        {
            if (ReferenceEquals(Chat, chat))
                return;
            Chat = chat;
            _version++;
            _loadedChatId = 0;
            Clear();
            if (chat != null && IsOpen)
                LoadAsync(chat).Forget();
        }

        private void Clear()
        {
            PhotoPath = null;
            Subtitle = string.Empty;
            IsSubtitleAccent = false;
            Phone = Username = Bio = Description = Link = LinkedChatTitle = null;
            _linkedChatId = 0;
            _userId = 0;
            _supergroupId = 0;
            _memberOffset = 0;
            IsBlocked = CanBlock = CanLeave = CanShowMembers = HasMoreMembers = false;
            MemberCount = MediaCount = FileCount = LinkCount = VoiceCount = 0;
            Members.Clear();
            MediaItems.Clear();
            FileItems.Clear();
            LinkItems.Clear();
            VoiceItems.Clear();
            _nextFromMessageId.Clear();
            _loadedTabs.Clear();
            OnPropertyChanged(nameof(IsCurrentTabEmpty));
            OnPropertyChanged(nameof(HasMoreInTab));
        }

        private async Task LoadAsync(ChatViewModel chatVm)
        {
            int version = _version;
            var chat = chatVm.Chat;
            _loadedChatId = chat.Id;
            IsLoading = true;
            try
            {
                PhotoPath = chatVm.Photo;
                RefreshMuted();
                Kind = chat.Type switch
                {
                    TdApi.ChatTypeSupergroup { IsChannel: true } => ChatInfoKind.Channel,
                    TdApi.ChatTypePrivate or TdApi.ChatTypeSecret => ChatInfoKind.User,
                    _ => ChatInfoKind.Group,
                };
                LoadBigPhotoAsync(chat, version).Forget();

                switch (chat.Type)
                {
                    case TdApi.ChatTypePrivate p:
                        await LoadUserAsync(p.UserId, version);
                        break;
                    case TdApi.ChatTypeSecret s:
                        await LoadUserAsync(s.UserId, version);
                        break;
                    case TdApi.ChatTypeBasicGroup b:
                        await LoadBasicGroupAsync(b.BasicGroupId, version);
                        break;
                    case TdApi.ChatTypeSupergroup s:
                        await LoadSupergroupAsync(s.SupergroupId, version);
                        break;
                }
                if (version != _version)
                    return;

                LoadCountsAsync(chat.Id, version).Forget();
                var tab = ChatInfoRules.DefaultTab(Kind, CanShowMembers);
                SelectedTab = tab;
                if (tab == ChatInfoTab.Members)
                    _loadedTabs.Add(tab); // the first page came with the group info
                else
                    await LoadTabAsync(tab, version);
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException || ex is InvalidOperationException)
            {
                Debug.WriteLine($"[InfoPanel] chat {chat.Id}: {ex.Message}");
            }
            finally
            {
                if (version == _version)
                    IsLoading = false;
            }
        }

        private async Task LoadBigPhotoAsync(TdApi.Chat chat, int version)
        {
            var big = chat.Photo?.Big;
            if (big == null)
                return;
            try
            {
                string path = big.Local.IsDownloadingCompleted ? big.Local.Path : await _files.DownloadAsync(big.Id, 4);
                if (version == _version)
                    PhotoPath = path;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[InfoPanel] photo: {ex.Message}");
            }
        }

        private async Task LoadUserAsync(long userId, int version)
        {
            _userId = userId;
            var user = await _users.GetAsync(userId);
            if (version != _version)
                return;
            ApplyUser(user);

            var full = await _client.SendAsync<TdApi.UserFullInfo>(new TdApi.GetUserFullInfo { UserId = userId });
            if (version != _version)
                return;
            Bio = string.IsNullOrWhiteSpace(full.Bio?.Text) ? (full.BotInfo?.ShortDescription is { Length: > 0 } d ? d : null) : full.Bio.Text;
            IsBlocked = full.BlockList is TdApi.BlockListMain;
        }

        private void ApplyUser(TdApi.User user)
        {
            Phone = ChatInfoRules.FormatPhone(user.PhoneNumber);
            Username = ChatInfoRules.Mention(user.Usernames?.ActiveUsernames);
            bool deleted = user.Type is TdApi.UserTypeDeleted;
            CanBlock = !deleted && !user.IsSupport && Chat != null && Chat.Chat.Id != MyChatId();
            if (user.Type is TdApi.UserTypeBot)
            {
                Subtitle = L.Tr("Info_Bot");
                IsSubtitleAccent = false;
            }
            else
            {
                Subtitle = UserStatusConverter.Text(user.Status);
                IsSubtitleAccent = user.Status is TdApi.UserStatusOnline;
            }
        }

        // Saved Messages is the private chat with oneself; its chat id is our user id.
        private static long MyChatId() => WpfGram.Global.Data?.User?.Id ?? 0;

        private async Task LoadBasicGroupAsync(long basicGroupId, int version)
        {
            var group = await _client.SendAsync<TdApi.BasicGroup>(new TdApi.GetBasicGroup { BasicGroupId = basicGroupId });
            if (version != _version)
                return;
            MemberCount = group.MemberCount;
            CanLeave = group.IsActive && group.Status is not (TdApi.ChatMemberStatusLeft or TdApi.ChatMemberStatusBanned);
            Subtitle = L.Plural("Info_Members", group.MemberCount);

            var full = await _client.SendAsync<TdApi.BasicGroupFullInfo>(new TdApi.GetBasicGroupFullInfo { BasicGroupId = basicGroupId });
            if (version != _version)
                return;
            Description = string.IsNullOrWhiteSpace(full.Description) ? null : full.Description;
            Link = full.InviteLink?.InviteLink;
            CanShowMembers = true;
            await AddMembersAsync(full.Members ?? Array.Empty<TdApi.ChatMember>(), version);
            HasMoreMembers = false;
        }

        private async Task LoadSupergroupAsync(long supergroupId, int version)
        {
            _supergroupId = supergroupId;
            var group = await _client.SendAsync<TdApi.Supergroup>(new TdApi.GetSupergroup { SupergroupId = supergroupId });
            if (version != _version)
                return;
            Link = ChatInfoRules.PublicLink(group.Usernames?.ActiveUsernames);
            CanLeave = group.Status is not (TdApi.ChatMemberStatusLeft or TdApi.ChatMemberStatusBanned)
                && !(group.Status is TdApi.ChatMemberStatusCreator { IsMember: false });
            SetMemberCount(group.MemberCount, group.IsChannel);

            var full = await _client.SendAsync<TdApi.SupergroupFullInfo>(new TdApi.GetSupergroupFullInfo { SupergroupId = supergroupId });
            if (version != _version)
                return;
            Description = string.IsNullOrWhiteSpace(full.Description) ? null : full.Description;
            Link ??= full.InviteLink?.InviteLink;
            if (full.MemberCount > 0)
                SetMemberCount(full.MemberCount, group.IsChannel);

            if (full.LinkedChatId != 0)
            {
                _linkedChatId = full.LinkedChatId;
                try
                {
                    var linked = await _client.SendAsync<TdApi.Chat>(new TdApi.GetChat { ChatId = full.LinkedChatId });
                    if (version != _version)
                        return;
                    LinkedChatTitle = linked.Title;
                }
                catch (Exception ex) when (ex is TdException || ex is TimeoutException)
                {
                    Debug.WriteLine($"[InfoPanel] linked chat: {ex.Message}");
                }
            }

            if (!group.IsChannel && full.CanGetMembers)
            {
                CanShowMembers = true;
                await LoadSupergroupMembersAsync(version);
            }
        }

        private void SetMemberCount(int count, bool channel)
        {
            MemberCount = count;
            Subtitle = channel ? L.Plural("Info_Subscribers", count) : L.Plural("Info_Members", count);
        }

        private async Task LoadCountsAsync(long chatId, int version)
        {
            async Task<int> Count(TdApi.SearchMessagesFilter filter)
            {
                try
                {
                    var count = await _client.SendAsync<TdApi.Count>(new TdApi.GetChatMessageCount { ChatId = chatId, Filter = filter, ReturnLocal = false });
                    return count.CountValue;
                }
                catch (Exception ex) when (ex is TdException || ex is TimeoutException)
                {
                    Debug.WriteLine($"[InfoPanel] count: {ex.Message}");
                    return 0;
                }
            }

            var media = Count(new TdApi.SearchMessagesFilterPhotoAndVideo());
            var files = Count(new TdApi.SearchMessagesFilterDocument());
            var links = Count(new TdApi.SearchMessagesFilterUrl());
            var voice = Count(new TdApi.SearchMessagesFilterVoiceNote());
            await Task.WhenAll(media, files, links, voice);
            if (version != _version)
                return;
            MediaCount = media.Result;
            FileCount = files.Result;
            LinkCount = links.Result;
            VoiceCount = voice.Result;
        }

        private void RefreshMuted() => IsMuted = (Chat?.Chat.NotificationSettings?.MuteFor ?? 0) > 0;

        private void RefreshTexts()
        {
            OnPropertyChanged(nameof(Title));
            OnPropertyChanged(nameof(NotificationsText));
            OnPropertyChanged(nameof(MuteButtonText));
            OnPropertyChanged(nameof(BlockText));
            OnPropertyChanged(nameof(LeaveText));
            if (IsUser && _users.TryGet(_userId, out var user))
                ApplyUser(user);
            else if (IsGroupOrChannel && MemberCount > 0)
                Subtitle = IsChannel ? L.Plural("Info_Subscribers", MemberCount) : L.Plural("Info_Members", MemberCount);
            foreach (var member in Members)
                member.RefreshStatus();
        }

        private void OnUserUpdated(TdApi.User user)
        {
            if (!IsShown)
                return;
            if (IsUser && user.Id == _userId)
                ApplyUser(user);
            foreach (var member in Members)
            {
                if (member.UserId == user.Id)
                    member.Update(user);
            }
        }

        #endregion

        #region Members

        private async Task LoadSupergroupMembersAsync(int version)
        {
            var page = await _client.SendAsync<TdApi.ChatMembers>(new TdApi.GetSupergroupMembers
            {
                SupergroupId = _supergroupId,
                Filter = new TdApi.SupergroupMembersFilterRecent(),
                Offset = _memberOffset,
                Limit = MemberPageSize,
            });
            if (version != _version)
                return;
            _memberOffset += page.Members.Length;
            HasMoreMembers = page.Members.Length > 0 && _memberOffset < page.TotalCount;
            await AddMembersAsync(page.Members, version);
        }

        private async Task AddMembersAsync(IEnumerable<TdApi.ChatMember> members, int version)
        {
            var created = new List<InfoMemberViewModel>();
            foreach (var member in members)
            {
                if (member.MemberId is not TdApi.MessageSenderUser sender)
                    continue; // anonymous admins / channels posting in the group
                if (Members.Any(m => m.UserId == sender.UserId) || created.Any(m => m.UserId == sender.UserId))
                    continue;
                TdApi.User user;
                try
                {
                    user = await _users.GetAsync(sender.UserId);
                }
                catch (Exception ex) when (ex is TdException || ex is TimeoutException)
                {
                    Debug.WriteLine($"[InfoPanel] member {sender.UserId}: {ex.Message}");
                    continue;
                }
                if (version != _version)
                    return;
                created.Add(new InfoMemberViewModel(user, RoleOf(member.Status), CustomTitle(member.Status), _files));
            }

            // Sort only the new page, so loading more does not reshuffle what is already on screen.
            foreach (var vm in ChatInfoRules.OrderMembers(created, m => m.Role, m => m.IsOnline))
                Members.Add(vm);
            OnPropertyChanged(nameof(IsCurrentTabEmpty));
            OnPropertyChanged(nameof(HasMoreInTab));
        }

        private static MemberRole RoleOf(TdApi.ChatMemberStatus status) => status switch
        {
            TdApi.ChatMemberStatusCreator => MemberRole.Owner,
            TdApi.ChatMemberStatusAdministrator => MemberRole.Admin,
            _ => MemberRole.Member,
        };

        private static string? CustomTitle(TdApi.ChatMemberStatus status) => status switch
        {
            TdApi.ChatMemberStatusCreator c when !string.IsNullOrWhiteSpace(c.CustomTitle) => c.CustomTitle,
            TdApi.ChatMemberStatusAdministrator a when !string.IsNullOrWhiteSpace(a.CustomTitle) => a.CustomTitle,
            _ => null,
        };

        [RelayCommand]
        private async Task OpenMemberAsync(InfoMemberViewModel? member)
        {
            if (member == null)
                return;
            try
            {
                var chat = await _client.SendAsync<TdApi.Chat>(new TdApi.CreatePrivateChat { UserId = member.UserId, Force = false });
                OpenChatRequested?.Invoke(chat.Id);
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                ShowError("Error_OpenChatFailed", ex);
            }
        }

        #endregion

        #region Shared media

        [RelayCommand]
        private Task LoadMoreAsync()
        {
            if (Chat == null || _isLoadingTab)
                return Task.CompletedTask;
            int version = _version;
            return SelectedTab == ChatInfoTab.Members
                ? (HasMoreMembers && _supergroupId != 0 ? LoadMoreMembersAsync(version) : Task.CompletedTask)
                : LoadTabAsync(SelectedTab, version, more: true);
        }

        private async Task LoadMoreMembersAsync(int version)
        {
            _isLoadingTab = true;
            try
            {
                await LoadSupergroupMembersAsync(version);
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                Debug.WriteLine($"[InfoPanel] members: {ex.Message}");
            }
            finally
            {
                _isLoadingTab = false;
            }
        }

        private async Task LoadTabAsync(ChatInfoTab tab, int version, bool more = false)
        {
            if (Chat == null || tab == ChatInfoTab.Members)
                return;
            long chatId = Chat.Chat.Id;
            long from = 0;
            if (more && (!_nextFromMessageId.TryGetValue(tab, out from) || from == 0))
                return;

            TdApi.SearchMessagesFilter filter = tab switch
            {
                ChatInfoTab.Media => new TdApi.SearchMessagesFilterPhotoAndVideo(),
                ChatInfoTab.Files => new TdApi.SearchMessagesFilterDocument(),
                ChatInfoTab.Links => new TdApi.SearchMessagesFilterUrl(),
                _ => new TdApi.SearchMessagesFilterVoiceNote(),
            };

            _isLoadingTab = true;
            if (!more)
                IsLoading = true;
            try
            {
                var found = await _client.SendAsync<TdApi.FoundChatMessages>(new TdApi.SearchChatMessages
                {
                    ChatId = chatId,
                    Query = string.Empty,
                    SenderId = null,
                    FromMessageId = from,
                    Offset = 0,
                    Limit = MediaPageSize,
                    Filter = filter,
                    MessageThreadId = 0,
                });
                if (version != _version)
                    return;

                _loadedTabs.Add(tab);
                _nextFromMessageId[tab] = found.NextFromMessageId;
                foreach (var message in found.Messages)
                    AddItem(tab, message);
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                Debug.WriteLine($"[InfoPanel] {tab}: {ex.Message}");
            }
            finally
            {
                _isLoadingTab = false;
                if (version == _version)
                {
                    if (!more)
                        IsLoading = false;
                    OnPropertyChanged(nameof(IsCurrentTabEmpty));
                    OnPropertyChanged(nameof(HasMoreInTab));
                }
            }
        }

        private void AddItem(ChatInfoTab tab, TdApi.Message message)
        {
            var loc = LocalizationService.Instance;
            string date = RelativeDate.DayAndTime(DateTimeOffset.FromUnixTimeSeconds(message.Date).LocalDateTime,
                DateTime.Now, loc.Culture, loc.DateLabels);

            switch (tab)
            {
                case ChatInfoTab.Media:
                    var item = InfoMediaItem.From(message, _files);
                    if (item != null)
                        MediaItems.Add(item);
                    break;

                case ChatInfoTab.Files:
                    switch (message.Content)
                    {
                        case TdApi.MessageDocument doc:
                            FileItems.Add(new InfoListItem(message.Id,
                                string.IsNullOrEmpty(doc.Document.FileName) ? L.Tr("Info_TabFiles") : doc.Document.FileName,
                                ChatInfoRules.FormatSize(doc.Document.DocumentValue?.Size ?? 0, loc.Culture) + " · " + date));
                            break;
                        case TdApi.MessageAudio audio:
                            string name = string.IsNullOrEmpty(audio.Audio.Title) ? audio.Audio.FileName : audio.Audio.Title;
                            FileItems.Add(new InfoListItem(message.Id, name,
                                ChatInfoRules.FormatDuration(audio.Audio.Duration) + " · " + date));
                            break;
                    }
                    break;

                case ChatInfoTab.Links:
                    var text = TextOf(message.Content);
                    var webPage = (message.Content as TdApi.MessageText)?.WebPage;
                    string? url = ChatInfoRules.FirstUrl(text?.Text, text?.Entities?
                        .Where(e => e.Type is TdApi.TextEntityTypeUrl or TdApi.TextEntityTypeTextUrl)
                        .Select(e => new UrlSpan(e.Offset, e.Length, (e.Type as TdApi.TextEntityTypeTextUrl)?.Url)))
                        ?? webPage?.Url;
                    if (url == null)
                        break;
                    string title = webPage != null && !string.IsNullOrWhiteSpace(webPage.Title)
                        ? webPage.Title
                        : ChatInfoRules.OneLine(text?.Text, 80);
                    LinkItems.Add(new InfoListItem(message.Id, string.IsNullOrEmpty(title) ? url : title, url) { Url = url });
                    break;

                case ChatInfoTab.Voice:
                    if (message.Content is TdApi.MessageVoiceNote voice)
                        VoiceItems.Add(new InfoListItem(message.Id, date, ChatInfoRules.FormatDuration(voice.VoiceNote.Duration)));
                    break;
            }
        }

        private static TdApi.FormattedText? TextOf(TdApi.MessageContent content) => content switch
        {
            TdApi.MessageText t => t.Text,
            TdApi.MessagePhoto p => p.Caption,
            TdApi.MessageVideo v => v.Caption,
            TdApi.MessageDocument d => d.Caption,
            TdApi.MessageAudio a => a.Caption,
            TdApi.MessageAnimation a => a.Caption,
            TdApi.MessageVoiceNote v => v.Caption,
            _ => null,
        };

        [RelayCommand]
        private void OpenMediaItem(InfoMediaItem? item)
        {
            if (item != null)
                OpenMessageRequested?.Invoke(item.MessageId);
        }

        [RelayCommand]
        private void OpenListItem(InfoListItem? item)
        {
            if (item != null)
                OpenMessageRequested?.Invoke(item.MessageId);
        }

        /// <summary>Opens a shared link in the browser (http/https/tg only, like links in messages).</summary>
        [RelayCommand]
        private void OpenUrl(string? url)
        {
            if (string.IsNullOrWhiteSpace(url))
                return;
            string absolute = ChatInfoRules.ToAbsoluteUrl(url.Trim());
            if (!Uri.TryCreate(absolute, UriKind.Absolute, out var uri)
                || uri.Scheme is not ("http" or "https" or "tg"))
                return;
            try
            {
                Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException)
            {
                Debug.WriteLine($"[InfoPanel] open {uri}: {ex.Message}");
            }
        }

        #endregion

        #region Actions

        [RelayCommand]
        private void Compose() => ComposeRequested?.Invoke();

        [RelayCommand]
        private void Search() => SearchRequested?.Invoke();

        [RelayCommand]
        private void ToggleMute() => SetMutedAsync(!IsMuted).Forget();

        [RelayCommand]
        private void OpenLinkedChat()
        {
            if (_linkedChatId != 0)
                OpenChatRequested?.Invoke(_linkedChatId);
        }

        /// <summary>Copies a phone number, @username or link (the rows of the panel).</summary>
        [RelayCommand]
        private void Copy(string? text)
        {
            if (string.IsNullOrEmpty(text))
                return;
            try
            {
                Clipboard.SetText(text);
            }
            catch (System.Runtime.InteropServices.COMException ex)
            {
                Debug.WriteLine($"[InfoPanel] clipboard: {ex.Message}"); // another app holds the clipboard
            }
        }

        /// <summary>"Share" of a channel: copies its link with https://.</summary>
        [RelayCommand]
        private void CopyLink()
        {
            if (!string.IsNullOrEmpty(Link))
                Copy(ChatInfoRules.ToAbsoluteUrl(Link));
        }

        private async Task SetMutedAsync(bool mute)
        {
            var chat = Chat?.Chat;
            var current = chat?.NotificationSettings;
            if (chat == null || current == null)
                return;

            IsMuted = mute; // at once; UpdateChatNotificationSettings confirms (or RefreshMuted reverts)
            var settings = new TdApi.ChatNotificationSettings
            {
                UseDefaultMuteFor = false,
                MuteFor = mute ? MuteForever : 0,
                UseDefaultSound = current.UseDefaultSound,
                SoundId = current.SoundId,
                UseDefaultShowPreview = current.UseDefaultShowPreview,
                ShowPreview = current.ShowPreview,
                UseDefaultMuteStories = current.UseDefaultMuteStories,
                MuteStories = current.MuteStories,
                UseDefaultStorySound = current.UseDefaultStorySound,
                StorySoundId = current.StorySoundId,
                UseDefaultShowStorySender = current.UseDefaultShowStorySender,
                ShowStorySender = current.ShowStorySender,
                UseDefaultDisablePinnedMessageNotifications = current.UseDefaultDisablePinnedMessageNotifications,
                DisablePinnedMessageNotifications = current.DisablePinnedMessageNotifications,
                UseDefaultDisableMentionNotifications = current.UseDefaultDisableMentionNotifications,
                DisableMentionNotifications = current.DisableMentionNotifications,
            };
            try
            {
                await _client.SendAsync<TdApi.Ok>(new TdApi.SetChatNotificationSettings { ChatId = chat.Id, NotificationSettings = settings });
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                RefreshMuted();
                ShowError("Info_ActionFailed", ex);
            }
        }

        [RelayCommand]
        private async Task ToggleBlockAsync()
        {
            if (_userId == 0 || Chat == null)
                return;
            bool block = !IsBlocked;
            if (block && !await _dialogs.ConfirmAsync(L.Tr("Info_Block"), L.Format("Info_BlockConfirm", Chat.Chat.Title), L.Tr("Info_Block"), danger: true))
                return;
            try
            {
                await _client.SendAsync<TdApi.Ok>(new TdApi.SetMessageSenderBlockList
                {
                    SenderId = new TdApi.MessageSenderUser { UserId = _userId },
                    BlockList = block ? new TdApi.BlockListMain() : null,
                });
                IsBlocked = block;
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                ShowError("Info_ActionFailed", ex);
            }
        }

        [RelayCommand]
        private async Task ClearHistoryAsync()
        {
            var chat = Chat;
            if (chat == null)
                return;
            if (!await _dialogs.ConfirmAsync(L.Tr("Info_ClearHistory"), L.Tr("Info_ClearHistoryConfirm"), L.Tr("Info_ClearHistory"), danger: true))
                return;
            try
            {
                await _client.SendAsync<TdApi.Ok>(new TdApi.DeleteChatHistory { ChatId = chat.Chat.Id, RemoveFromChatList = false, Revoke = false });
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                ShowError("Info_ActionFailed", ex);
            }
        }

        [RelayCommand]
        private async Task LeaveAsync()
        {
            var chat = Chat;
            if (chat == null || !CanLeave)
                return;
            if (!await _dialogs.ConfirmAsync(LeaveText, L.Format("Info_LeaveConfirm", chat.Chat.Title), L.Tr("Info_Leave"), danger: true))
                return;
            try
            {
                await _client.SendAsync<TdApi.Ok>(new TdApi.LeaveChat { ChatId = chat.Chat.Id });
                if (ReferenceEquals(Chat, chat))
                    CanLeave = false;
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                ShowError("Info_ActionFailed", ex);
            }
        }

        private static void ShowError(string titleKey, Exception ex)
        {
            Debug.WriteLine($"[InfoPanel] {titleKey}: {ex}");
            MessageBox.Show(L.Error(titleKey, ex), "WpfGram", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        #endregion
    }

    /// <summary>A member row: avatar, name, status, role.</summary>
    public sealed partial class InfoMemberViewModel : ObservableObject
    {
        private TdApi.User _user;

        public InfoMemberViewModel(TdApi.User user, MemberRole role, string? customTitle, FileStore files)
        {
            _user = user;
            Role = role;
            _customTitle = customTitle;
            RefreshStatus();
            LoadPhotoAsync(files).Forget();
        }

        private readonly string? _customTitle;

        public long UserId => _user.Id;
        public MemberRole Role { get; }

        public string Name => _user.Type is TdApi.UserTypeDeleted
            ? L.Tr("Info_DeletedAccount")
            : $"{_user.FirstName} {_user.LastName}".Trim();

        /// <summary>The custom admin title if set, else "owner" / "admin"; empty for members.</summary>
        public string RoleText => _customTitle ?? (ChatInfoRules.RoleKey(Role) is { } key ? L.Tr(key) : string.Empty);

        public Brush AvatarBrush => IdToColorConverter.AvatarBrush(_user.Id);
        public string Letter => string.IsNullOrEmpty(Name) ? "?" : char.ToUpperInvariant(Name[0]).ToString();

        [ObservableProperty]
        private string _status = string.Empty;
        [ObservableProperty]
        private bool _isOnline;
        [ObservableProperty]
        private string? _photo;

        public void Update(TdApi.User user)
        {
            _user = user;
            OnPropertyChanged(nameof(Name));
            RefreshStatus();
        }

        public void RefreshStatus()
        {
            IsOnline = _user.Status is TdApi.UserStatusOnline;
            Status = _user.Type is TdApi.UserTypeBot ? L.Tr("Info_Bot") : UserStatusConverter.Text(_user.Status);
            OnPropertyChanged(nameof(RoleText));
        }

        private async Task LoadPhotoAsync(FileStore files)
        {
            var small = _user.ProfilePhoto?.Small;
            if (small == null)
                return;
            try
            {
                Photo = small.Local.IsDownloadingCompleted ? small.Local.Path : await files.DownloadAsync(small.Id, 2);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[InfoPanel] member photo: {ex.Message}");
            }
        }
    }

    /// <summary>A photo or video in the Media grid: blurred preview first, then the real thumbnail.</summary>
    public sealed partial class InfoMediaItem : ObservableObject
    {
        // Thumbnails are ~116 px squares; decode a bit larger for sharpness on high-DPI screens.
        private const int DecodeWidth = 240;

        private InfoMediaItem(long messageId, ImageSource? preview, string? duration)
        {
            MessageId = messageId;
            Thumbnail = preview;
            Duration = duration;
        }

        public long MessageId { get; }
        /// <summary>"0:42" on videos, null on photos.</summary>
        public string? Duration { get; }
        public bool IsVideo => Duration != null;

        [ObservableProperty]
        private ImageSource? _thumbnail;

        public static InfoMediaItem? From(TdApi.Message message, FileStore files)
        {
            switch (message.Content)
            {
                case TdApi.MessagePhoto photo:
                {
                    var item = new InfoMediaItem(message.Id, MediaThumbnails.Mini(photo.Photo?.Minithumbnail), null);
                    item.LoadPhotoAsync(photo.Photo, files).Forget();
                    return item;
                }
                case TdApi.MessageVideo video:
                {
                    var item = new InfoMediaItem(message.Id, MediaThumbnails.Mini(video.Video?.Minithumbnail),
                        ChatInfoRules.FormatDuration(video.Video?.Duration ?? 0));
                    item.LoadVideoAsync(video.Video, files).Forget();
                    return item;
                }
                default:
                    return null;
            }
        }

        private async Task LoadPhotoAsync(TdApi.Photo? photo, FileStore files)
        {
            // The smallest size that still fills the cell ("m" is 320 px); the largest if all are smaller.
            var size = photo?.Sizes?.OrderBy(s => s.Width).FirstOrDefault(s => s.Width >= DecodeWidth)
                       ?? photo?.Sizes?.OrderBy(s => s.Width).LastOrDefault();
            if (size?.Photo == null)
                return;
            try
            {
                string path = size.Photo.Local.IsDownloadingCompleted ? size.Photo.Local.Path : await files.DownloadAsync(size.Photo.Id, 3);
                var image = MediaThumbnails.Load(path, DecodeWidth);
                if (image != null)
                    Thumbnail = image;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[InfoPanel] media {MessageId}: {ex.Message}");
            }
        }

        private async Task LoadVideoAsync(TdApi.Video? video, FileStore files)
        {
            var image = await MediaThumbnails.LoadAsync(video?.Thumbnail, files);
            if (image != null)
                Thumbnail = image;
        }
    }

    /// <summary>A row of the Files, Links and Voice tabs.</summary>
    public sealed class InfoListItem
    {
        public InfoListItem(long messageId, string title, string subtitle)
        {
            MessageId = messageId;
            Title = title;
            Subtitle = subtitle;
        }

        public long MessageId { get; }
        public string Title { get; }
        public string Subtitle { get; }
        /// <summary>Links tab: the link itself.</summary>
        public string? Url { get; init; }
    }
}
