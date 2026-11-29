using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;

using CommunityToolkit.Mvvm.ComponentModel;

using WpfGram.Extensions;
using WpfGram.Services.Telegram;

namespace WpfGram.ViewModels
{
    /// <summary>A reaction as an emoji or a custom emoji image (chips and the reaction picker).</summary>
    public partial class ReactionOptionViewModel : ObservableObject
    {
        public ReactionOptionViewModel(string key, ReactionService? service)
        {
            Key = key;
            Emoji = ReactionRules.EmojiOf(key);
            if (ReactionRules.CustomEmojiIdOf(key) is long id && service != null)
                LoadCustomEmoji(id, service).Forget();
        }

        public string Key { get; }

        /// <summary>The emoji of an ordinary reaction; null for a custom emoji.</summary>
        public string? Emoji { get; }

        public bool IsCustom => Emoji == null;

        /// <summary>Local image of a custom emoji once loaded.</summary>
        [ObservableProperty]
        private string? _customEmojiPath;

        private async Task LoadCustomEmoji(long id, ReactionService service)
        {
            CustomEmojiPath = await service.GetCustomEmojiPathAsync(id);
        }
    }

    /// <summary>A reaction chip under a message: the emoji with the count, or with up to three mini avatars.</summary>
    public partial class ReactionChipViewModel : ReactionOptionViewModel
    {
        private readonly ReactionService? _service;

        public ReactionChipViewModel(string key, ReactionService? service) : base(key, service)
        {
            _service = service;
        }

        [ObservableProperty]
        private int _count;
        [ObservableProperty]
        private string _countText = string.Empty;
        [ObservableProperty]
        private bool _isChosen;
        [ObservableProperty]
        private bool _showAvatars;

        public ObservableCollection<ReactionSenderViewModel> Senders { get; } = new();

        /// <summary>Takes the new state; avatars are reused when the same senders stay. UI thread only.</summary>
        public void Update(ReactionState state, bool isChannel)
        {
            Count = state.Count;
            CountText = ReactionRules.FormatCount(state.Count);
            IsChosen = state.IsChosen;
            ShowAvatars = ReactionRules.ShowAvatars(state, isChannel);

            IReadOnlyList<long> ids = ShowAvatars ? ReactionRules.AvatarSenders(state) : System.Array.Empty<long>();
            if (Senders.Select(s => s.Id).SequenceEqual(ids))
                return;
            var known = Senders.ToDictionary(s => s.Id);
            Senders.Clear();
            foreach (long id in ids)
                Senders.Add(known.TryGetValue(id, out var existing) ? existing : new ReactionSenderViewModel(id, _service));
        }
    }

    /// <summary>A mini avatar (18 px) of someone who reacted: photo over the coloured first letter.</summary>
    public partial class ReactionSenderViewModel : ObservableObject
    {
        public ReactionSenderViewModel(long id, ReactionService? service)
        {
            Id = id;
            if (service != null)
                Load(service).Forget();
        }

        public long Id { get; }

        [ObservableProperty]
        private string _name = string.Empty;
        [ObservableProperty]
        private string? _photo;

        private async Task Load(ReactionService service)
        {
            var (name, photo) = await service.GetSenderAsync(Id);
            Name = name;
            Photo = photo;
        }
    }
}
