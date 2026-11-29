using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using CommunityToolkit.Mvvm.ComponentModel;

using Wpf.Ui.Controls;

using WpfGram.Emoji;
using WpfGram.Extensions;
using WpfGram.Localization;
using WpfGram.Services.Telegram;
using WpfGram.Shell;

using TdApi = Telegram.Td.Api;

namespace WpfGram.ViewModels
{
    /// <summary>An emoji in the grid: what is shown and inserted, and its catalog entry (skin tones).</summary>
    public sealed class EmojiCellViewModel
    {
        public EmojiCellViewModel(string emoji, EmojiEntry? entry)
        {
            Emoji = emoji;
            Entry = entry;
        }

        public string Emoji { get; }
        public EmojiEntry? Entry { get; }

        /// <summary>Hold to pick one of the five skin tones.</summary>
        public bool HasSkinTones => Entry?.HasSkinTones == true;

        /// <summary>The base form and the five tones, for the hold popup.</summary>
        public IReadOnlyList<string> AllTones => Entry is { HasSkinTones: true } e ? e.Variants.Prepend(e.Emoji).ToArray() : new[] { Emoji };
    }

    /// <summary>A category button at the bottom of the panel.</summary>
    public partial class EmojiCategoryTab : ObservableObject
    {
        public EmojiCategoryTab(int section, SymbolRegular symbol, string titleKey)
        {
            Section = section;
            Symbol = symbol;
            TitleKey = titleKey;
        }

        public int Section { get; }
        public SymbolRegular Symbol { get; }
        public string TitleKey { get; }
        public string Title => L.Tr(TitleKey);

        [ObservableProperty]
        private bool _isCurrent;
    }

    /// <summary>
    /// The emoji tab of the composer's panel: recent emoji (settings.json) and the Unicode categories as
    /// fixed-height rows for a virtualizing list, and search through TDLib's emoji keywords (SearchEmojis)
    /// in the UI language, falling back to the English names offline.
    /// </summary>
    public partial class EmojiPanelViewModel : ObservableObject
    {
        public const int PerRow = 8;
        public const double HeaderHeight = 30;
        public const double RowHeight = 42;
        private const int RecentSection = 0;
        private static readonly TimeSpan SearchDelay = TimeSpan.FromMilliseconds(250);

        // Catalog id -> (resource key of the header, category button icon). Section = index + 1.
        private static readonly (string Id, string TitleKey, SymbolRegular Symbol)[] CategoryInfo =
        {
            ("smileys", "Emoji_Smileys", SymbolRegular.Emoji24),
            ("people", "Emoji_People", SymbolRegular.HandWave24),
            ("nature", "Emoji_Nature", SymbolRegular.AnimalDog24),
            ("food", "Emoji_Food", SymbolRegular.FoodApple24),
            ("activity", "Emoji_Activity", SymbolRegular.SportSoccer24),
            ("travel", "Emoji_Travel", SymbolRegular.VehicleCar24),
            ("objects", "Emoji_Objects", SymbolRegular.Lightbulb24),
            ("symbols", "Emoji_Symbols", SymbolRegular.Heart24),
            ("flags", "Emoji_Flags", SymbolRegular.Flag24),
        };

        private static readonly Lazy<EmojiCatalog?> LazyCatalog = new(LoadCatalog, LazyThreadSafetyMode.ExecutionAndPublication);

        private readonly ITelegramClient _client;
        private readonly ISettingsService _settings;
        private CancellationTokenSource? _searchCts;
        // Cells of each catalog category, built once (the rows are rebuilt only for the recent section).
        private IReadOnlyList<EmojiCellViewModel>[]? _categoryCells;

        public EmojiPanelViewModel(ITelegramClient client, ISettingsService settings)
        {
            _client = client;
            _settings = settings;
            Tabs = new[] { new EmojiCategoryTab(RecentSection, SymbolRegular.History24, "Emoji_Recent") }
                .Concat(CategoryInfo.Select((c, i) => new EmojiCategoryTab(i + 1, c.Symbol, c.TitleKey)))
                .ToArray();
        }

        public static EmojiCatalog? Catalog => LazyCatalog.Value;

        public IReadOnlyList<EmojiCategoryTab> Tabs { get; }

        /// <summary>What the list shows: the categories, or the search results (no headers).</summary>
        [ObservableProperty]
        private IReadOnlyList<EmojiGridRow<EmojiCellViewModel>> _rows = Array.Empty<EmojiGridRow<EmojiCellViewModel>>();

        [ObservableProperty]
        private string _searchText = string.Empty;

        [ObservableProperty]
        private bool _isSearching;

        /// <summary>A search that found nothing.</summary>
        [ObservableProperty]
        private bool _isEmpty;

        /// <summary>An emoji was picked: insert it into the composer.</summary>
        public event Action<string>? EmojiPicked;

        /// <summary>The panel opened: recent emoji and the header language may have changed. UI thread.</summary>
        public void Refresh()
        {
            if (!IsSearching)
                Rows = BuildCategoryRows();
        }

        /// <summary>Inserts <paramref name="emoji"/> and puts it first in the recent row.</summary>
        public void Pick(string emoji)
        {
            if (string.IsNullOrEmpty(emoji))
                return;
            _settings.Update(s => s.RecentEmoji = RecentEmoji.Push(s.RecentEmoji, emoji).ToArray());
            EmojiPicked?.Invoke(emoji);
        }

        /// <summary>The category button of the section at the top of the list.</summary>
        public void SetCurrentSection(int section)
        {
            foreach (var tab in Tabs)
                tab.IsCurrent = !IsSearching && tab.Section == section;
        }

        public double OffsetOf(int section) => EmojiGridLayout.OffsetOf(Rows, section, HeaderHeight, RowHeight);

        public int SectionAt(double offset) => EmojiGridLayout.SectionAt(Rows, offset, HeaderHeight, RowHeight);

        partial void OnSearchTextChanged(string value)
        {
            _searchCts?.Cancel();
            _searchCts?.Dispose();
            _searchCts = null;

            string query = value.Trim();
            if (query.Length == 0)
            {
                IsSearching = false;
                IsEmpty = false;
                Rows = BuildCategoryRows();
                return;
            }

            var cts = _searchCts = new CancellationTokenSource();
            SearchAsync(query, cts.Token).Forget();
        }

        private async Task SearchAsync(string query, CancellationToken ct)
        {
            try
            {
                await Task.Delay(SearchDelay, ct); // typing: wait for a pause
            }
            catch (OperationCanceledException)
            {
                return;
            }

            var catalog = Catalog;
            var found = new List<string>();
            try
            {
                // TDLib's keywords for the UI language, and English as a fallback (always available).
                var languages = new[] { LocalizationService.Instance.Language, Languages.English }.Distinct().ToArray();
                var result = await _client.SendAsync<TdApi.Emojis>(new TdApi.SearchEmojis(query, false, languages), ct);
                found.AddRange(result.EmojisValue ?? Array.Empty<string>());
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                Debug.WriteLine($"[EmojiPanel.Search] {query}: {ex.Message}");
            }
            catch (OperationCanceledException)
            {
                return;
            }
            if (ct.IsCancellationRequested)
                return;

            // Offline, or no keyword matched: the English names of the catalog.
            if (found.Count == 0 && catalog != null)
                found.AddRange(catalog.SearchNames(query).Select(e => e.Emoji));

            var seen = new HashSet<string>(StringComparer.Ordinal);
            var cells = new List<EmojiCellViewModel>();
            foreach (string emoji in found)
            {
                // Only what the panel's font can draw.
                var entry = catalog?.Find(emoji);
                if (entry == null || !seen.Add(entry.Emoji))
                    continue;
                cells.Add(new EmojiCellViewModel(entry.Emoji, entry));
            }

            IsSearching = true;
            IsEmpty = cells.Count == 0;
            SetCurrentSection(-1);
            Rows = EmojiGridLayout.BuildRows(new (string?, IReadOnlyList<EmojiCellViewModel>)[] { (null, cells) }, PerRow);
        }

        private IReadOnlyList<EmojiGridRow<EmojiCellViewModel>> BuildCategoryRows()
        {
            var catalog = Catalog;
            if (catalog == null)
                return Array.Empty<EmojiGridRow<EmojiCellViewModel>>();

            _categoryCells ??= CategoryInfo
                .Select(info => (IReadOnlyList<EmojiCellViewModel>)(catalog.Categories.FirstOrDefault(c => c.Id == info.Id)?.Emoji
                    .Select(e => new EmojiCellViewModel(e.Emoji, e)).ToArray() ?? Array.Empty<EmojiCellViewModel>()))
                .ToArray();

            var recent = _settings.Current.RecentEmoji
                .Select(e => (Emoji: e, Entry: catalog.Find(e)))
                .Where(x => x.Entry != null)
                .Select(x => new EmojiCellViewModel(x.Emoji, x.Entry))
                .ToArray();

            var sections = new List<(string?, IReadOnlyList<EmojiCellViewModel>)> { (L.Tr("Emoji_Recent"), recent) };
            for (int i = 0; i < CategoryInfo.Length; i++)
                sections.Add((L.Tr(CategoryInfo[i].TitleKey), _categoryCells[i]));
            return EmojiGridLayout.BuildRows(sections, PerRow);
        }

        private static EmojiCatalog? LoadCatalog()
        {
            try
            {
                using var stream = typeof(EmojiPanelViewModel).Assembly.GetManifestResourceStream("WpfGram.Assets.Emoji.emoji.json");
                if (stream == null)
                {
                    Debug.WriteLine("[EmojiPanel] emoji.json resource missing");
                    return null;
                }
                using var reader = new StreamReader(stream);
                return EmojiCatalog.Parse(reader.ReadToEnd());
            }
            catch (Exception ex) when (ex is IOException || ex is System.Text.Json.JsonException || ex is KeyNotFoundException || ex is InvalidOperationException)
            {
                Debug.WriteLine($"[EmojiPanel] emoji.json unreadable: {ex}");
                return null;
            }
        }
    }
}
