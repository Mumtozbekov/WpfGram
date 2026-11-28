using System;
using System.Collections.Generic;
using System.Linq;

namespace WpfGram.Services.Telegram
{
    public enum SearchStep
    {
        /// <summary>Nothing to move to.</summary>
        None,
        /// <summary><see cref="ChatSearchNavigator.Current"/> changed.</summary>
        Moved,
        /// <summary>The next result is not loaded yet: load the page from <see cref="ChatSearchNavigator.NextFromMessageId"/>.</summary>
        NeedsMore,
    }

    /// <summary>
    /// The results of a search inside one chat (SearchChatMessages), newest first, and the one
    /// currently shown. ↑ goes to older results (loading further pages), ↓ back to newer ones.
    /// Pure (no TDLib or WPF types), so it is unit tested.
    /// </summary>
    public sealed class ChatSearchNavigator
    {
        private readonly List<long> _ids = new();
        private readonly HashSet<long> _known = new();

        /// <summary>TDLib's approximate total; -1 if unknown.</summary>
        public int TotalCount { get; private set; }

        /// <summary>FoundChatMessages.NextFromMessageId of the last page; 0 when there are no more.</summary>
        public long NextFromMessageId { get; private set; }

        public bool HasMore => NextFromMessageId != 0;

        /// <summary>Index into the loaded results; -1 before the first one is shown.</summary>
        public int Index { get; private set; } = -1;

        public int LoadedCount => _ids.Count;

        public long? Current => Index >= 0 && Index < _ids.Count ? _ids[Index] : null;

        public bool CanGoOlder => Index + 1 < _ids.Count || HasMore;

        public bool CanGoNewer => Index > 0;

        public void Reset()
        {
            _ids.Clear();
            _known.Clear();
            TotalCount = 0;
            NextFromMessageId = 0;
            Index = -1;
        }

        /// <summary>Appends a page (older results). Ids already known are skipped.</summary>
        public void AddPage(IEnumerable<long> messageIds, int totalCount, long nextFromMessageId)
        {
            foreach (long id in messageIds ?? Enumerable.Empty<long>())
            {
                if (_known.Add(id))
                    _ids.Add(id);
            }
            TotalCount = totalCount;
            NextFromMessageId = nextFromMessageId;
        }

        /// <summary>↑: the next older result.</summary>
        public SearchStep Older()
        {
            if (Index + 1 < _ids.Count)
            {
                Index++;
                return SearchStep.Moved;
            }
            return HasMore ? SearchStep.NeedsMore : SearchStep.None;
        }

        /// <summary>↓: the next newer result.</summary>
        public SearchStep Newer()
        {
            if (Index <= 0)
                return SearchStep.None;
            Index--;
            return SearchStep.Moved;
        }

        /// <summary>"3 / 17", <paramref name="notFound"/> when nothing matched, or "" before anything was searched.</summary>
        public string Status(bool searched, string notFound = "")
        {
            if (!searched)
                return string.Empty;
            if (_ids.Count == 0)
                return notFound;
            int total = Math.Max(TotalCount, _ids.Count);
            return Index >= 0 ? $"{Index + 1} / {total}" : $"{total}";
        }
    }

    /// <summary>Combining the result lists of the chat search. Pure, unit tested.</summary>
    public static class SearchMerge
    {
        /// <summary>The global (public chat) results that are not already among the local ones, in order.</summary>
        public static List<long> GlobalOnly(IEnumerable<long> local, IEnumerable<long> global)
        {
            var shown = new HashSet<long>(local ?? Enumerable.Empty<long>());
            var result = new List<long>();
            foreach (long id in global ?? Enumerable.Empty<long>())
            {
                if (shown.Add(id))
                    result.Add(id);
            }
            return result;
        }
    }
}
