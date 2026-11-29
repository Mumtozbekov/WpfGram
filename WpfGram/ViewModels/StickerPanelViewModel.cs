using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media;

using CommunityToolkit.Mvvm.ComponentModel;

using WpfGram.Emoji;
using WpfGram.Extensions;
using WpfGram.Localization;
using WpfGram.Media;
using WpfGram.Services.Telegram;

using TdApi = Telegram.Td.Api;

namespace WpfGram.ViewModels
{
    /// <summary>
    /// A sticker cell (panel, suggestions) or a set icon: the still picture once it is needed, or the
    /// sticker's emoji when it has none (TGS/WEBM without a still thumbnail) or it is still loading.
    /// </summary>
    public partial class StickerItemViewModel : ObservableObject
    {
        private readonly StickerImageLoader _images;
        private TdApi.File? _still;
        private bool _wanted;

        public StickerItemViewModel(StickerImageLoader images, TdApi.Sticker? sticker = null)
        {
            _images = images;
            if (sticker != null)
                SetSticker(sticker);
        }

        /// <summary>Null while the set is not loaded yet (a placeholder).</summary>
        public TdApi.Sticker? Sticker { get; private set; }

        [ObservableProperty]
        private ImageSource? _image;

        /// <summary>Shown while there is no picture.</summary>
        [ObservableProperty]
        private string? _emoji;

        /// <summary>TGS: animated while the mouse is over the cell.</summary>
        public bool AnimatesOnHover => Sticker != null && StickerVisual.AnimatesOnHover(StickerService.KindOf(Sticker.Format));

        public void SetSticker(TdApi.Sticker sticker)
        {
            Sticker = sticker;
            Emoji = sticker.Emoji;
            SetStill(StickerService.StillFile(sticker));
            OnPropertyChanged(nameof(AnimatesOnHover));
        }

        /// <summary>A set icon: its own thumbnail file instead of a sticker's.</summary>
        public void SetStill(TdApi.File? still)
        {
            _still = still;
            if (_wanted)
                EnsureImage();
        }

        /// <summary>The cell is on screen: load the picture (from the LRU, or download + decode). UI thread.</summary>
        public void EnsureImage()
        {
            _wanted = true;
            var still = _still;
            if (still == null || Image != null)
                return;
            if (_images.TryGet(still.Id, out var cached))
            {
                Image = cached;
                return;
            }
            Load(still).Forget();
        }

        /// <summary>The cell left the screen (its container was recycled): drop the reference; the LRU decides.</summary>
        public void ReleaseImage()
        {
            _wanted = false;
            Image = null;
        }

        private async Task Load(TdApi.File still)
        {
            var image = await _images.LoadAsync(still);
            if (_wanted && ReferenceEquals(still, _still))
                Image = image;
        }
    }

    /// <summary>A section of the sticker panel ("recent" or an installed set) and its icon on the left.</summary>
    public partial class StickerSectionViewModel : ObservableObject
    {
        public StickerSectionViewModel(int section, long setId, string title, StickerItemViewModel? icon, IReadOnlyList<StickerItemViewModel> items, bool isLoaded)
        {
            Section = section;
            SetId = setId;
            Title = title;
            Icon = icon;
            Items = items;
            IsLoaded = isLoaded;
        }

        public int Section { get; }

        /// <summary>0 for "recent".</summary>
        public long SetId { get; }

        public bool IsRecent => SetId == 0;
        public string Title { get; }
        public StickerItemViewModel? Icon { get; }
        public IReadOnlyList<StickerItemViewModel> Items { get; set; }
        public bool IsLoaded { get; set; }
        public bool IsLoading { get; set; }

        [ObservableProperty]
        private bool _isCurrent;
    }

    /// <summary>
    /// The sticker tab of the composer panel: "recent" (GetRecentStickers) and the installed sets
    /// (GetInstalledStickerSets). A set's stickers are fetched (GetStickerSet) only when its rows come into
    /// view; until then its cells are placeholders sized from StickerSetInfo.Size, so the layout does not jump.
    /// </summary>
    public partial class StickerPanelViewModel : ObservableObject
    {
        public const int PerRow = 4;
        public const double HeaderHeight = 30;
        public const double RowHeight = 76;

        private readonly StickerService _stickers;
        private readonly StickerImageLoader _images;
        private volatile bool _dirty = true;
        private bool _loading;

        public StickerPanelViewModel(StickerService stickers, StickerImageLoader images)
        {
            _stickers = stickers;
            _images = images;
            // TDLib thread: only mark; the panel reloads the next time it is shown.
            _stickers.Changed += () =>
            {
                _dirty = true;
                _stickers.InvalidateSets();
            };
        }

        public ObservableCollection<StickerSectionViewModel> Sections { get; } = new();

        [ObservableProperty]
        private IReadOnlyList<EmojiGridRow<StickerItemViewModel>> _rows = Array.Empty<EmojiGridRow<StickerItemViewModel>>();

        /// <summary>No recent stickers and no installed sets.</summary>
        [ObservableProperty]
        private bool _isEmpty;

        /// <summary>A sticker was clicked: send it.</summary>
        public event Action<TdApi.Sticker>? StickerPicked;

        /// <summary>The sticker tab is shown: loads the sets the first time and after they changed. UI thread.</summary>
        public async Task OpenAsync()
        {
            if (!_dirty || _loading)
                return;
            _loading = true;
            _dirty = false;
            try
            {
                var setsTask = _stickers.GetInstalledSetsAsync();
                var recent = await _stickers.GetRecentAsync();
                var sets = await setsTask;

                Sections.Clear();
                Sections.Add(new StickerSectionViewModel(0, 0, L.Tr("Sticker_Recent"), null,
                    recent.Select(s => new StickerItemViewModel(_images, s)).ToArray(), isLoaded: true));
                int section = 1;
                foreach (var set in sets)
                {
                    var icon = new StickerItemViewModel(_images);
                    icon.SetStill(SetIconFile(set));
                    Sections.Add(new StickerSectionViewModel(section++, set.Id, set.Title ?? string.Empty, icon, Placeholders(set), isLoaded: false));
                }
                RebuildRows();
                IsEmpty = recent.Count == 0 && sets.Count == 0;
            }
            finally
            {
                _loading = false;
            }
        }

        // The covers TDLib sent with the set info, then empty cells up to the set's size.
        private IReadOnlyList<StickerItemViewModel> Placeholders(TdApi.StickerSetInfo set)
        {
            var covers = set.Covers ?? Array.Empty<TdApi.Sticker>();
            int size = Math.Max(set.Size, covers.Length);
            var items = new StickerItemViewModel[size];
            for (int i = 0; i < size; i++)
                items[i] = new StickerItemViewModel(_images, i < covers.Length ? covers[i] : null);
            return items;
        }

        // The set's own thumbnail if it is a still image, otherwise the first cover's still picture.
        private static TdApi.File? SetIconFile(TdApi.StickerSetInfo set)
        {
            if (StickerService.KindOf(set.Thumbnail) is ThumbnailKind.Webp or ThumbnailKind.Png or ThumbnailKind.Jpeg)
                return set.Thumbnail.File;
            var cover = set.Covers?.FirstOrDefault();
            return cover != null ? StickerService.StillFile(cover) : null;
        }

        private void RebuildRows() =>
            Rows = EmojiGridLayout.BuildRows(Sections.Select(s => ((string?)s.Title, s.Items)), PerRow);

        /// <summary>Rows of <paramref name="section"/> came into view: fetch the set's stickers once. UI thread.</summary>
        public void EnsureSectionLoaded(int section)
        {
            if (section < 0 || section >= Sections.Count)
                return;
            var s = Sections[section];
            if (s.IsLoaded || s.IsLoading)
                return;
            s.IsLoading = true;
            LoadSection(s).Forget();
        }

        private async Task LoadSection(StickerSectionViewModel section)
        {
            var set = await _stickers.GetSetAsync(section.SetId);
            section.IsLoading = false;
            if (set?.Stickers == null || !Sections.Contains(section))
                return;
            section.IsLoaded = true;

            var stickers = set.Stickers.Where(s => s != null).ToArray();
            if (stickers.Length == section.Items.Count)
            {
                // Same size: fill the placeholders in place, no layout change.
                for (int i = 0; i < stickers.Length; i++)
                {
                    if (section.Items[i].Sticker?.Id != stickers[i].Id)
                        section.Items[i].SetSticker(stickers[i]);
                }
                return;
            }
            section.Items = stickers.Select(s => new StickerItemViewModel(_images, s)).ToArray();
            RebuildRows();
        }

        public void Pick(StickerItemViewModel item)
        {
            if (item.Sticker != null)
                StickerPicked?.Invoke(item.Sticker);
        }

        public double OffsetOf(int section) => EmojiGridLayout.OffsetOf(Rows, section, HeaderHeight, RowHeight);

        public int SectionAt(double offset) => EmojiGridLayout.SectionAt(Rows, offset, HeaderHeight, RowHeight);

        public void SetCurrentSection(int section)
        {
            foreach (var s in Sections)
                s.IsCurrent = s.Section == section;
        }
    }
}
