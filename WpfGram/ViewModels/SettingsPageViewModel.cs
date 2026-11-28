using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using WpfGram.Extensions;
using WpfGram.Helpers;
using WpfGram.Localization;
using WpfGram.Media;
using WpfGram.Services;
using WpfGram.Services.Telegram;
using WpfGram.Shell;

using TdApi = Telegram.Td.Api;

namespace WpfGram.ViewModels
{
    /// <summary>A choice in a settings combo box; its label follows the UI language.</summary>
    public sealed class OptionItem<T> : ObservableObject
    {
        private readonly string _labelKey;

        public OptionItem(T value, string labelKey)
        {
            Value = value;
            _labelKey = labelKey;
        }

        public T Value { get; }

        public string Label => L.Tr(_labelKey);

        public void Refresh() => OnPropertyChanged(nameof(Label));

        /// <summary>The label: what screen readers announce for the combo box item.</summary>
        public override string ToString() => Label;
    }

    /// <summary>Downloaded files of one kind of chat (private chats, groups, channels or other).</summary>
    public sealed partial class StorageCategory : ObservableObject
    {
        public StorageCategory(string labelKey, long size, int count, long[]? chatIds)
        {
            LabelKey = labelKey;
            Size = size;
            Count = count;
            ChatIds = chatIds;
        }

        public string LabelKey { get; }

        public long Size { get; }

        public int Count { get; }

        /// <summary>The chats to clear; null for "Other" (everything except the other categories).</summary>
        public long[]? ChatIds { get; }

        public string Label => L.Tr(LabelKey);

        public string Details => $"{MediaFiles.FormatSize(Size)} · {L.Plural("Storage_FileCount", Count)}";

        public void Refresh()
        {
            OnPropertyChanged(nameof(Label));
            OnPropertyChanged(nameof(Details));
        }
    }

    /// <summary>One row of the active sessions list.</summary>
    public sealed class SessionItem : ObservableObject
    {
        private readonly int _lastActiveDate;

        public SessionItem(TdApi.Session session)
        {
            Id = session.Id;
            IsCurrent = session.IsCurrent;
            Title = $"{session.ApplicationName} {session.ApplicationVersion}".Trim();
            Device = string.Join(", ", new[] { session.DeviceModel, $"{session.Platform} {session.SystemVersion}".Trim() }
                .Where(s => !string.IsNullOrWhiteSpace(s)));
            Place = string.Join(" · ", new[] { session.Location, session.IpAddress }.Where(s => !string.IsNullOrWhiteSpace(s)));
            _lastActiveDate = session.LastActiveDate;
        }

        public long Id { get; }

        public bool IsCurrent { get; }

        public string Title { get; }

        public string Device { get; }

        public string Place { get; }

        public string LastActive
        {
            get
            {
                var loc = LocalizationService.Instance;
                var time = DateTimeOffset.FromUnixTimeSeconds(_lastActiveDate).LocalDateTime;
                return L.Format("Sessions_LastActive", RelativeDate.DayAndTime(time, DateTime.Now, loc.Culture, loc.DateLabels));
            }
        }

        public void Refresh() => OnPropertyChanged(nameof(LastActive));
    }

    /// <summary>
    /// The settings page. Telegram data (profile, notification scopes, storage, sessions) is loaded each
    /// time the page opens; app preferences go through <see cref="ISettingsService"/>.
    /// </summary>
    public sealed partial class SettingsPageViewModel : ObservableObject
    {
        // TDLib's sound ids: 0 = no sound, -1 = the default sound.
        private const long NoSound = 0;
        private const long DefaultSound = -1;

        private static readonly TdApi.NotificationSettingsScope[] Scopes =
        {
            new TdApi.NotificationSettingsScopePrivateChats(),
            new TdApi.NotificationSettingsScopeGroupChats(),
            new TdApi.NotificationSettingsScopeChannelChats(),
        };

        private readonly ITelegramClient _client;
        private readonly ISettingsService _settings;
        private readonly MessageDialogs _dialogs;
        private readonly ChatStore _chats;
        private readonly FileStore _files;
        private readonly Dictionary<Type, TdApi.ScopeNotificationSettings> _scopeSettings = new();
        private CancellationTokenSource? _usernameCheck;
        private TdApi.User? _me;
        private string _savedBio = string.Empty;
        private string _savedUsername = string.Empty;
        private bool _loadingProfile;
        private bool _loadingScopes;

        public SettingsPageViewModel(ITelegramClient client, ISettingsService settings, SettingsViewModel window,
            MessageDialogs dialogs, ChatStore chats, FileStore files)
        {
            _client = client;
            _settings = settings;
            _dialogs = dialogs;
            _chats = chats;
            _files = files;
            Window = window;

            Themes = new[]
            {
                new OptionItem<AppTheme>(AppTheme.System, "Theme_System"),
                new OptionItem<AppTheme>(AppTheme.Light, "Theme_Light"),
                new OptionItem<AppTheme>(AppTheme.Dark, "Theme_Dark"),
            };
            TextSizes = new[]
            {
                new OptionItem<MessageTextSize>(MessageTextSize.Small, "FontSize_Small"),
                new OptionItem<MessageTextSize>(MessageTextSize.Normal, "FontSize_Normal"),
                new OptionItem<MessageTextSize>(MessageTextSize.Large, "FontSize_Large"),
            };

            LocalizationService.Instance.LanguageChanged += RefreshTexts;
        }

        /// <summary>Tray behaviour and autostart (shared with the tray menu).</summary>
        public SettingsViewModel Window { get; }

        #region Appearance

        public IReadOnlyList<OptionItem<AppTheme>> Themes { get; }

        public IReadOnlyList<OptionItem<MessageTextSize>> TextSizes { get; }

        public IReadOnlyList<LanguageInfo> LanguageList => Languages.All;

        public AppTheme Theme
        {
            get => _settings.Current.Theme;
            set => _settings.Update(s => s.Theme = value);
        }

        public MessageTextSize TextSize
        {
            get => _settings.Current.MessageTextSize;
            set => _settings.Update(s => s.MessageTextSize = value);
        }

        /// <summary>Switches at once; every bound text and date follows (no restart).</summary>
        public string Language
        {
            get => LocalizationService.Instance.Language;
            set => _settings.Update(s => s.Language = value);
        }

        private void RefreshTexts()
        {
            foreach (var item in Themes)
                item.Refresh();
            foreach (var item in TextSizes)
                item.Refresh();
            foreach (var category in StorageCategories)
                category.Refresh();
            foreach (var session in Sessions)
                session.Refresh();
            OnPropertyChanged(nameof(Language));
            OnPropertyChanged(nameof(OtherSessionsEmpty));
        }

        #endregion

        /// <summary>Loads the Telegram data shown on the page. Called each time the page is opened.</summary>
        public Task LoadAsync()
        {
            Window.Refresh();
            OnPropertyChanged(nameof(NotificationsEnabled));
            return Task.WhenAll(LoadProfileAsync(), LoadScopesAsync(), LoadSessionsAsync(), LoadStorageAsync());
        }

        #region Profile

        /// <summary>The profile photo (null while there is none or it is still downloading).</summary>
        [ObservableProperty]
        private System.Windows.Media.ImageSource? _avatar;

        [ObservableProperty]
        private string _firstName = string.Empty;

        [ObservableProperty]
        private string _lastName = string.Empty;

        [ObservableProperty]
        private string _username = string.Empty;

        [ObservableProperty]
        private string _bio = string.Empty;

        /// <summary>Result of the live username check ("Checking...", "taken", ...); empty when there is nothing to say.</summary>
        [ObservableProperty]
        private string _usernameStatus = string.Empty;

        [ObservableProperty]
        private bool _usernameStatusIsError;

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(SaveProfileCommand))]
        private bool _usernameUsable = true;

        [ObservableProperty]
        private string _profileStatus = string.Empty;

        private async Task LoadProfileAsync()
        {
            _loadingProfile = true;
            try
            {
                _me = await _client.SendAsync<TdApi.User>(new TdApi.GetMe());
                var full = await _client.SendAsync<TdApi.UserFullInfo>(new TdApi.GetUserFullInfo(_me.Id));

                FirstName = _me.FirstName ?? string.Empty;
                LastName = _me.LastName ?? string.Empty;
                _savedUsername = _me.Usernames?.EditableUsername ?? string.Empty;
                Username = _savedUsername;
                _savedBio = full.Bio?.Text ?? string.Empty;
                Bio = _savedBio;
                UsernameStatus = string.Empty;
                UsernameUsable = true;
                ProfileStatus = string.Empty;
                await LoadAvatarAsync(_me);
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException || ex is InvalidOperationException)
            {
                Debug.WriteLine($"[Settings] Profile: {ex.Message}");
            }
            finally
            {
                _loadingProfile = false;
            }
        }

        private async Task LoadAvatarAsync(TdApi.User me)
        {
            var photo = me.ProfilePhoto?.Big;
            if (photo == null)
            {
                Avatar = null;
                return;
            }
            try
            {
                string path = photo.Local.IsDownloadingCompleted ? photo.Local.Path : await _files.DownloadAsync(photo.Id);
                var bitmap = new System.Windows.Media.Imaging.BitmapImage();
                bitmap.BeginInit();
                bitmap.UriSource = new Uri(path);
                bitmap.DecodePixelWidth = 192;
                bitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; // do not lock the file
                bitmap.EndInit();
                bitmap.Freeze();
                Avatar = bitmap;
            }
            catch (Exception ex) when (ex is TdException || ex is InvalidOperationException || ex is OperationCanceledException
                || ex is System.IO.IOException || ex is NotSupportedException || ex is UriFormatException)
            {
                Avatar = null;
            }
        }

        // Live check while typing (400 ms after the last key), like the official apps.
        partial void OnUsernameChanged(string value)
        {
            _usernameCheck?.Cancel();
            if (_loadingProfile || _me == null)
                return;

            string name = NormalizeUsername(value);
            if (name.Length == 0 || string.Equals(name, _savedUsername, StringComparison.OrdinalIgnoreCase))
            {
                UsernameStatus = string.Empty; // removing the username, or unchanged
                UsernameStatusIsError = false;
                UsernameUsable = true;
                return;
            }

            UsernameStatus = L.Tr("Username_Checking");
            UsernameStatusIsError = false;
            UsernameUsable = false;
            var cts = _usernameCheck = new CancellationTokenSource();
            CheckUsernameAsync(_me.Id, name, cts.Token).Forget();
        }

        private async Task CheckUsernameAsync(long selfChatId, string name, CancellationToken ct)
        {
            try
            {
                await Task.Delay(400, ct);
                // The private chat with yourself has your user id as chat id.
                var result = await _client.SendAsync<TdApi.CheckChatUsernameResult>(new TdApi.CheckChatUsername(selfChatId, name), ct);
                if (ct.IsCancellationRequested)
                    return;
                (string key, bool ok) = result switch
                {
                    TdApi.CheckChatUsernameResultOk => ("Username_Available", true),
                    TdApi.CheckChatUsernameResultUsernameOccupied => ("Username_Occupied", false),
                    TdApi.CheckChatUsernameResultUsernamePurchasable => ("Username_Purchasable", false),
                    TdApi.CheckChatUsernameResultPublicChatsTooMany => ("Username_TooMany", false),
                    TdApi.CheckChatUsernameResultPublicGroupsUnavailable => ("Username_Unavailable", false),
                    _ => ("Username_Invalid", false),
                };
                UsernameStatus = ok ? L.Format(key, "@" + name) : L.Tr(key);
                UsernameStatusIsError = !ok;
                UsernameUsable = ok;
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                // TDLib rejects malformed names (too short, bad characters) with an error instead of a result.
                if (ct.IsCancellationRequested)
                    return;
                UsernameStatus = L.Tr("Username_Invalid");
                UsernameStatusIsError = true;
                UsernameUsable = false;
            }
        }

        private static string NormalizeUsername(string? value) => (value ?? string.Empty).Trim().TrimStart('@');

        private bool CanSaveProfile() => UsernameUsable;

        [RelayCommand(CanExecute = nameof(CanSaveProfile))]
        private async Task SaveProfileAsync()
        {
            if (_me == null)
                return;
            string first = FirstName.Trim(), last = LastName.Trim(), bio = Bio.Trim(), username = NormalizeUsername(Username);
            if (first.Length == 0)
            {
                ProfileStatus = L.Tr("Profile_FirstNameRequired");
                return;
            }

            try
            {
                if (first != _me.FirstName || last != (_me.LastName ?? string.Empty))
                    await _client.SendAsync<TdApi.Ok>(new TdApi.SetName(first, last));
                if (!string.Equals(username, _savedUsername, StringComparison.Ordinal))
                    await _client.SendAsync<TdApi.Ok>(new TdApi.SetUsername(username));
                if (bio != _savedBio)
                    await _client.SendAsync<TdApi.Ok>(new TdApi.SetBio(bio));

                await LoadProfileAsync();
                ProfileStatus = L.Tr("Profile_Saved");
                TgClientHelper.OnCurrentUserUpdated(_me!).Forget(); // the drawer shows the new name
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                ShowError("Profile_SaveFailed", ex);
            }
        }

        [RelayCommand]
        private async Task ChangePhotoAsync()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = L.Tr("Profile_PhotoDialogTitle"),
                Filter = $"{L.Tr("Attach_Images")}|*.jpg;*.jpeg;*.png;*.webp;*.bmp",
            };
            if (dialog.ShowDialog() != true)
                return;
            try
            {
                await _client.SendAsync<TdApi.Ok>(new TdApi.SetProfilePhoto(
                    new TdApi.InputChatPhotoStatic(new TdApi.InputFileLocal(dialog.FileName)), false));
                await LoadProfileAsync();
                TgClientHelper.OnCurrentUserUpdated(_me!).Forget();
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                ShowError("Profile_PhotoFailed", ex);
            }
        }

        #endregion

        #region Notifications

        /// <summary>Toasts on this computer (local setting).</summary>
        public bool NotificationsEnabled
        {
            get => _settings.Current.NotificationsEnabled;
            set => _settings.Update(s => s.NotificationsEnabled = value);
        }

        /// <summary>Telegram's sound setting for private chats, groups and channels (synced to all devices).</summary>
        [ObservableProperty]
        private bool _notificationSound = true;

        /// <summary>Telegram's message preview setting for all three scopes (synced to all devices).</summary>
        [ObservableProperty]
        private bool _notificationPreview = true;

        [ObservableProperty]
        private bool _scopesLoaded;

        private async Task LoadScopesAsync()
        {
            _loadingScopes = true;
            try
            {
                foreach (var scope in Scopes)
                    _scopeSettings[scope.GetType()] = await _client.SendAsync<TdApi.ScopeNotificationSettings>(new TdApi.GetScopeNotificationSettings(scope));
                // The private chats scope stands for all three; they are changed together.
                var main = _scopeSettings[typeof(TdApi.NotificationSettingsScopePrivateChats)];
                NotificationSound = main.SoundId != NoSound;
                NotificationPreview = main.ShowPreview;
                ScopesLoaded = true;
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException || ex is InvalidOperationException)
            {
                Debug.WriteLine($"[Settings] Notification scopes: {ex.Message}");
            }
            finally
            {
                _loadingScopes = false;
            }
        }

        partial void OnNotificationSoundChanged(bool value) => SaveScopesAsync().Forget();

        partial void OnNotificationPreviewChanged(bool value) => SaveScopesAsync().Forget();

        private async Task SaveScopesAsync()
        {
            if (_loadingScopes || !ScopesLoaded)
                return;
            try
            {
                foreach (var scope in Scopes)
                {
                    var s = _scopeSettings[scope.GetType()];
                    // Turning the sound back on keeps a custom sound the user had; otherwise the default one.
                    long soundId = NotificationSound ? (s.SoundId != NoSound ? s.SoundId : DefaultSound) : NoSound;
                    var updated = new TdApi.ScopeNotificationSettings(s.MuteFor, soundId, NotificationPreview,
                        s.UseDefaultMuteStories, s.MuteStories, s.StorySoundId, s.ShowStorySender,
                        s.DisablePinnedMessageNotifications, s.DisableMentionNotifications);
                    await _client.SendAsync<TdApi.Ok>(new TdApi.SetScopeNotificationSettings(scope, updated));
                    // Keep the custom sound id for a later "on" (only the "off" state is 0).
                    if (NotificationSound)
                        _scopeSettings[scope.GetType()] = updated;
                    else
                        _scopeSettings[scope.GetType()] = new TdApi.ScopeNotificationSettings(s.MuteFor, s.SoundId, NotificationPreview,
                            s.UseDefaultMuteStories, s.MuteStories, s.StorySoundId, s.ShowStorySender,
                            s.DisablePinnedMessageNotifications, s.DisableMentionNotifications);
                }
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                ShowError("Notify_SaveFailed", ex);
                await LoadScopesAsync(); // show what Telegram really has
            }
        }

        #endregion

        #region Storage

        [ObservableProperty]
        private string _filesSize = string.Empty;

        [ObservableProperty]
        private string _databaseSize = string.Empty;

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(ClearCategoryCommand), nameof(ClearAllCommand))]
        private bool _isStorageBusy;

        public ObservableCollection<StorageCategory> StorageCategories { get; } = new();

        private async Task LoadStorageAsync()
        {
            IsStorageBusy = true;
            FilesSize = DatabaseSize = L.Tr("Storage_Calculating");
            try
            {
                // Fast: totals from TDLib's counters, shown at once.
                var fast = await _client.SendAsync<TdApi.StorageStatisticsFast>(new TdApi.GetStorageStatisticsFast());
                FilesSize = $"{MediaFiles.FormatSize(fast.FilesSize)} · {L.Plural("Storage_FileCount", fast.FileCount)}";
                DatabaseSize = MediaFiles.FormatSize(fast.DatabaseSize + fast.LanguagePackDatabaseSize + fast.LogSize);

                // Slow: walks the files to split them by chat.
                var full = await _client.SendAsync<TdApi.StorageStatistics>(new TdApi.GetStorageStatistics(1000));
                var groups = new Dictionary<string, (long Size, int Count, List<long> Ids)>
                {
                    ["Storage_Private"] = (0, 0, new List<long>()),
                    ["Storage_Groups"] = (0, 0, new List<long>()),
                    ["Storage_Channels"] = (0, 0, new List<long>()),
                    ["Storage_Other"] = (0, 0, new List<long>()),
                };
                foreach (var byChat in full.ByChat ?? Array.Empty<TdApi.StorageStatisticsByChat>())
                {
                    string key = await CategoryOfAsync(byChat.ChatId);
                    var g = groups[key];
                    if (byChat.ChatId != 0)
                        g.Ids.Add(byChat.ChatId);
                    groups[key] = (g.Size + byChat.Size, g.Count + byChat.Count, g.Ids);
                }

                StorageCategories.Clear();
                foreach (var (key, g) in groups)
                {
                    if (g.Size > 0)
                        StorageCategories.Add(new StorageCategory(key, g.Size, g.Count, key == "Storage_Other" ? null : g.Ids.ToArray()));
                }
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException || ex is InvalidOperationException)
            {
                Debug.WriteLine($"[Settings] Storage: {ex.Message}");
                FilesSize = DatabaseSize = string.Empty;
                ShowError("Storage_LoadFailed", ex);
            }
            finally
            {
                IsStorageBusy = false;
            }
        }

        private async Task<string> CategoryOfAsync(long chatId)
        {
            if (chatId == 0)
                return "Storage_Other"; // TDLib's bucket for files not tied to a chat (and chats past the limit)
            TdApi.Chat chat;
            try
            {
                chat = _chats.TryGet(chatId, out var cached) ? cached : await _chats.GetAsync(chatId);
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                return "Storage_Other";
            }
            return chat.Type switch
            {
                TdApi.ChatTypePrivate or TdApi.ChatTypeSecret => "Storage_Private",
                TdApi.ChatTypeSupergroup { IsChannel: true } => "Storage_Channels",
                TdApi.ChatTypeSupergroup or TdApi.ChatTypeBasicGroup => "Storage_Groups",
                _ => "Storage_Other",
            };
        }

        private bool CanClearStorage() => !IsStorageBusy;

        [RelayCommand(CanExecute = nameof(CanClearStorage))]
        private async Task ClearCategoryAsync(StorageCategory? category)
        {
            if (category == null)
                return;
            if (!await _dialogs.ConfirmAsync(L.Tr("Storage_ClearTitle"), L.Format("Storage_ClearText", category.Label),
                    L.Tr("Storage_Clear"), danger: true))
                return;

            // "Other" has no chat list of its own: everything except the chats of the other categories.
            long[]? exclude = category.ChatIds == null
                ? StorageCategories.Where(c => c.ChatIds != null).SelectMany(c => c.ChatIds!).ToArray()
                : null;
            await OptimizeAsync(category.ChatIds, exclude);
        }

        [RelayCommand(CanExecute = nameof(CanClearStorage))]
        private async Task ClearAllAsync()
        {
            if (await _dialogs.ConfirmAsync(L.Tr("Storage_ClearTitle"), L.Tr("Storage_ClearAllText"), L.Tr("Storage_ClearAll"), danger: true))
                await OptimizeAsync(null, null);
        }

        // size/ttl/count/immunity 0: delete every file it may (TDLib keeps files that are in use).
        private async Task OptimizeAsync(long[]? chatIds, long[]? excludeChatIds)
        {
            IsStorageBusy = true;
            try
            {
                await _client.SendAsync<TdApi.StorageStatistics>(new TdApi.OptimizeStorage(0, 0, 0, 0, null, chatIds, excludeChatIds, false, 0));
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                ShowError("Storage_Failed", ex);
            }
            finally
            {
                IsStorageBusy = false;
            }
            await LoadStorageAsync();
        }

        #endregion

        #region Sessions

        public ObservableCollection<SessionItem> Sessions { get; } = new();

        [ObservableProperty]
        private SessionItem? _currentSession;

        public bool OtherSessionsEmpty => Sessions.Count == 0;

        [RelayCommand]
        private async Task LoadSessionsAsync()
        {
            try
            {
                var result = await _client.SendAsync<TdApi.Sessions>(new TdApi.GetActiveSessions());
                var all = (result.SessionsValue ?? Array.Empty<TdApi.Session>()).Select(s => new SessionItem(s)).ToList();
                CurrentSession = all.FirstOrDefault(s => s.IsCurrent);
                Sessions.Clear();
                foreach (var session in all.Where(s => !s.IsCurrent))
                    Sessions.Add(session);
                OnPropertyChanged(nameof(OtherSessionsEmpty));
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException || ex is InvalidOperationException)
            {
                Debug.WriteLine($"[Settings] Sessions: {ex.Message}");
            }
        }

        [RelayCommand]
        private async Task TerminateSessionAsync(SessionItem? session)
        {
            if (session == null || session.IsCurrent)
                return;
            if (!await _dialogs.ConfirmAsync(L.Tr("Sessions_TerminateTitle"), L.Format("Sessions_TerminateText", session.Title),
                    L.Tr("Sessions_Terminate"), danger: true))
                return;
            try
            {
                await _client.SendAsync<TdApi.Ok>(new TdApi.TerminateSession(session.Id));
                Sessions.Remove(session);
                OnPropertyChanged(nameof(OtherSessionsEmpty));
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                ShowError("Sessions_Failed", ex);
            }
        }

        #endregion

        /// <summary>
        /// LogOut after a confirmation. TDLib then goes LoggingOut → Closed; the app drops the account's
        /// data, creates a new client and shows the login page (App.ResetAccount).
        /// </summary>
        [RelayCommand]
        private async Task LogOutAsync()
        {
            if (!await _dialogs.ConfirmAsync(L.Tr("Logout_Title"), L.Tr("Logout_Text"), L.Tr("Settings_LogOut"), danger: true))
                return;
            try
            {
                await _client.SendAsync<TdApi.Ok>(new TdApi.LogOut());
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                ShowError("Logout_Failed", ex);
            }
        }

        private static void ShowError(string titleKey, Exception ex)
        {
            Debug.WriteLine($"[Settings] {titleKey}: {ex}");
            MessageBox.Show(L.Error(titleKey, ex), "WpfGram", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
