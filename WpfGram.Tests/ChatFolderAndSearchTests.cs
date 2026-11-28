using WpfGram.Services.Telegram;

namespace WpfGram.Tests;

public class ChatFolderTabsTests
{
    private static readonly (int, string, string?)[] TwoFolders = { (3, "Ish", "Work"), (7, "Botlar", "Bots") };

    private static string[] Keys(IReadOnlyList<FolderTabInfo> tabs) => tabs.Select(t => t.Key).ToArray();

    [Fact]
    public void Main_first_by_default_and_archive_last()
    {
        var tabs = ChatFolderTabs.Build(TwoFolders, 0);
        Assert.Equal(new[] { "main", "folder:3", "folder:7", "archive" }, Keys(tabs));
        // Named by the UI language, not by the store.
        Assert.Equal("", tabs[0].Title);
        Assert.Equal("", tabs[^1].Title);
        Assert.Equal("Ish", tabs[1].Title);
    }

    [Theory]
    [InlineData(1, new[] { "folder:3", "main", "folder:7", "archive" })]
    [InlineData(2, new[] { "folder:3", "folder:7", "main", "archive" })]
    [InlineData(99, new[] { "folder:3", "folder:7", "main", "archive" })] // clamped
    [InlineData(-1, new[] { "main", "folder:3", "folder:7", "archive" })]
    public void Main_goes_to_MainChatListPosition(int position, string[] expected)
    {
        Assert.Equal(expected, Keys(ChatFolderTabs.Build(TwoFolders, position)));
    }

    [Fact]
    public void No_folders_gives_main_and_archive()
    {
        Assert.Equal(new[] { "main", "archive" }, Keys(ChatFolderTabs.Build(Array.Empty<(int, string, string?)>(), 0)));
    }

    [Fact]
    public void Keeps_icon_and_id_and_skips_duplicates_and_empty_titles()
    {
        var tabs = ChatFolderTabs.Build(new (int, string, string?)[] { (3, "Ish", "Work"), (3, "Again", null), (5, " ", null) }, 0);

        Assert.Equal(new[] { "main", "folder:3", "folder:5", "archive" }, Keys(tabs));
        Assert.Equal(3, tabs[1].FolderId);
        Assert.Equal("Work", tabs[1].IconName);
        Assert.Equal("", tabs[2].Title); // untitled: the view model names it "Folder 5" in the UI language
    }

    // The two shapes of TDLib's ChatFolderInfo title.
    private sealed class OldInfo { public string Title { get; set; } = ""; }
    private sealed class FormattedText { public string Text { get; set; } = ""; }
    private sealed class ChatFolderName { public FormattedText Text { get; set; } = new(); }
    private sealed class NewInfo { public ChatFolderName Name { get; set; } = new(); }

    [Fact]
    public void ReadTitle_supports_string_title_and_formatted_name()
    {
        Assert.Equal("Ish", ChatFolderTabs.ReadTitle(new OldInfo { Title = "Ish" }));
        Assert.Equal("Do'stlar 👋", ChatFolderTabs.ReadTitle(new NewInfo { Name = new ChatFolderName { Text = new FormattedText { Text = "Do'stlar 👋" } } }));
        Assert.Equal("", ChatFolderTabs.ReadTitle(null));
        Assert.Equal("", ChatFolderTabs.ReadTitle(new object()));
    }
}

public class ChatSearchNavigatorTests
{
    [Fact]
    public void Older_walks_the_loaded_results_then_asks_for_more()
    {
        var nav = new ChatSearchNavigator();
        nav.AddPage(new long[] { 50, 40 }, totalCount: 3, nextFromMessageId: 40);

        Assert.Equal(SearchStep.Moved, nav.Older());
        Assert.Equal(50, nav.Current);
        Assert.Equal(SearchStep.Moved, nav.Older());
        Assert.Equal(40, nav.Current);
        Assert.True(nav.CanGoOlder);
        Assert.Equal(SearchStep.NeedsMore, nav.Older());
        Assert.Equal(40, nav.Current); // unchanged until the page arrives

        nav.AddPage(new long[] { 40, 30 }, 3, 0); // 40 again: TDLib may repeat the boundary
        Assert.Equal(SearchStep.Moved, nav.Older());
        Assert.Equal(30, nav.Current);
        Assert.False(nav.CanGoOlder);
        Assert.Equal(SearchStep.None, nav.Older());
        Assert.Equal("3 / 3", nav.Status(searched: true));
    }

    [Fact]
    public void Newer_goes_back_and_stops_at_the_newest()
    {
        var nav = new ChatSearchNavigator();
        nav.AddPage(new long[] { 9, 8, 7 }, 3, 0);
        nav.Older();
        nav.Older();

        Assert.True(nav.CanGoNewer);
        Assert.Equal(SearchStep.Moved, nav.Newer());
        Assert.Equal(9, nav.Current);
        Assert.False(nav.CanGoNewer);
        Assert.Equal(SearchStep.None, nav.Newer());
    }

    [Fact]
    public void Status_texts()
    {
        var nav = new ChatSearchNavigator();
        Assert.Equal("", nav.Status(searched: false));
        Assert.Equal("", nav.Status(searched: true));
        Assert.Equal("Not found", nav.Status(searched: true, notFound: "Not found"));

        nav.AddPage(new long[] { 5, 4 }, totalCount: -1, nextFromMessageId: 4); // total unknown
        Assert.Equal("2", nav.Status(true));
        nav.Older();
        Assert.Equal("1 / 2", nav.Status(true));
    }

    [Fact]
    public void Reset_forgets_everything()
    {
        var nav = new ChatSearchNavigator();
        nav.AddPage(new long[] { 5 }, 1, 5);
        nav.Older();
        nav.Reset();

        Assert.Null(nav.Current);
        Assert.Equal(0, nav.LoadedCount);
        Assert.False(nav.HasMore);
        Assert.Equal(SearchStep.None, nav.Older());
    }
}

public class SearchMergeTests
{
    [Fact]
    public void GlobalOnly_drops_local_results_and_duplicates_keeping_order()
    {
        var result = SearchMerge.GlobalOnly(new long[] { 1, 2 }, new long[] { 3, 2, 4, 3, 1 });
        Assert.Equal(new long[] { 3, 4 }, result);
    }
}

public class MessageListClearTests
{
    [Fact]
    public void Clear_empties_the_list_but_keeps_retired_ids()
    {
        var list = new MessageList<long[]>(m => m[0]);
        list.AddNewest(new long[] { 1 });
        list.Remove(new long[] { 1 });
        list.AddNewest(new long[] { 2 });

        list.Clear();

        Assert.Empty(list.Items);
        Assert.False(list.Contains(2));
        Assert.True(list.AddNewest(new long[] { 2 })); // shown again after a jump
        Assert.False(list.AddNewest(new long[] { 1 })); // deleted stays deleted
    }
}
