using WpfGram.Notifications;
using WpfGram.Shell;

namespace WpfGram.Tests;

public class LaunchOptionsTests
{
    [Fact]
    public void NoArguments_ShowsTheWindow()
    {
        var options = LaunchOptions.Parse(Array.Empty<string>());
        Assert.False(options.StartMinimized);
        Assert.False(options.StartHidden);
    }

    [Theory]
    [InlineData("--minimized")]
    [InlineData("--MINIMIZED")]
    public void Minimized_StartsHidden(string arg)
    {
        var options = LaunchOptions.Parse(new[] { arg });
        Assert.True(options.StartMinimized);
        Assert.True(options.StartHidden);
    }

    [Fact]
    public void ToastActivation_StartsHiddenButIsNotMinimized()
    {
        var options = LaunchOptions.Parse(new[] { "-ToastActivated" });
        Assert.True(options.ToastActivated);
        Assert.False(options.StartMinimized);
        Assert.True(options.StartHidden);
    }

    [Fact]
    public void UnknownArgumentsAndNull_AreIgnored()
    {
        Assert.Equal(LaunchOptions.Default, LaunchOptions.Parse(new[] { "foo", "-minimized" }));
        Assert.Equal(LaunchOptions.Default, LaunchOptions.Parse(null));
    }
}

public class AutoStartCommandTests
{
    [Fact]
    public void Build_QuotesPathWithSpacesAndAddsMinimized()
    {
        Assert.Equal("\"C:\\Program Files\\WpfGram\\WpfGram.exe\" --minimized",
            AutoStartCommand.Build(@"C:\Program Files\WpfGram\WpfGram.exe"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("C:\\a\"b.exe")]
    public void Build_RejectsEmptyOrQuotedPaths(string path)
    {
        Assert.Throws<ArgumentException>(() => AutoStartCommand.Build(path));
    }

    [Fact]
    public void Matches_SamePathIgnoringCaseAndSpaces()
    {
        const string exe = @"C:\Apps\WpfGram\WpfGram.exe";
        Assert.True(AutoStartCommand.Matches("  \"c:\\apps\\wpfgram\\WpfGram.exe\" --minimized ", exe));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("\"C:\\Old\\WpfGram.exe\" --minimized")]
    [InlineData("\"C:\\Apps\\WpfGram\\WpfGram.exe\"")]
    public void Matches_FalseForMissingMovedOrNotMinimized(string? stored)
    {
        Assert.False(AutoStartCommand.Matches(stored, @"C:\Apps\WpfGram\WpfGram.exe"));
    }
}

public class AppSettingsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wpfgram-tests-" + Guid.NewGuid().ToString("N"));

    public AppSettingsTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void MissingFile_GivesDefaults()
    {
        Assert.True(AppSettings.Load(Path.Combine(_dir, "none.json")).CloseToTray);
    }

    [Fact]
    public void CorruptFile_GivesDefaults()
    {
        string path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, "{ not json");
        Assert.True(AppSettings.Load(path).CloseToTray);
    }

    [Fact]
    public void SaveThenLoad_RoundTrips_AndLeavesNoTempFile()
    {
        string path = Path.Combine(_dir, "settings.json");
        new AppSettings { CloseToTray = false }.Save(path);
        new AppSettings { CloseToTray = false }.Save(path); // overwrite works too

        Assert.False(AppSettings.Load(path).CloseToTray);
        Assert.False(File.Exists(path + ".tmp"));
    }
}

public class ForegroundStateTests
{
    [Fact]
    public void ChatIsInFront_OnlyWhenWindowActiveAndChatOpen()
    {
        var state = new ForegroundState();
        state.SetOpenChat(42);
        Assert.False(state.IsChatInFront(42)); // window not active

        state.SetWindowActive(true);
        Assert.True(state.IsChatInFront(42));
        Assert.False(state.IsChatInFront(7)); // another chat

        state.SetWindowActive(false); // minimized / hidden to tray / another app focused
        Assert.False(state.IsChatInFront(42));
    }

    [Fact]
    public void NoOpenChat_IsNeverInFront()
    {
        var state = new ForegroundState();
        state.SetWindowActive(true);
        Assert.False(state.IsChatInFront(0));
    }

    [Fact]
    public void Changed_RaisedOnlyOnRealChanges()
    {
        var state = new ForegroundState();
        int raised = 0;
        state.Changed += () => raised++;

        state.SetWindowActive(true);
        state.SetWindowActive(true);
        state.SetOpenChat(5);
        state.SetOpenChat(5);
        state.SetOpenChat(0);

        Assert.Equal(3, raised);
    }
}

public class UnreadBadgeTests
{
    [Theory]
    [InlineData(-1, null)]
    [InlineData(0, null)]
    [InlineData(1, "1")]
    [InlineData(99, "99")]
    [InlineData(100, "99+")]
    [InlineData(12345, "99+")]
    public void Format(int count, string? expected) => Assert.Equal(expected, UnreadBadge.Format(count));

    [Fact]
    public void ToolTip_MentionsCountOnlyWhenUnread()
    {
        Assert.Equal("WpfGram", UnreadBadge.ToolTip(0));
        Assert.Contains("3", UnreadBadge.ToolTip(3));
    }
}

public class NotificationTrackerTests
{
    [Fact]
    public void NewNotifications_AreReportedOnce()
    {
        var tracker = new NotificationTracker();

        var first = tracker.Apply(1, 100, new[] { 10, 11 }, Array.Empty<int>(), 2);
        Assert.Equal(new[] { 10, 11 }, first.Added);

        // TDLib repeats a known id (e.g. together with a new one): only the new one is shown.
        var second = tracker.Apply(1, 100, new[] { 11, 12 }, Array.Empty<int>(), 3);
        Assert.Equal(new[] { 12 }, second.Added);
        Assert.True(tracker.Contains(1, 10));
        Assert.True(tracker.TryGetChatId(1, out long chatId));
        Assert.Equal(100, chatId);
    }

    [Fact]
    public void Removed_OnlyReportsKnownIds()
    {
        var tracker = new NotificationTracker();
        tracker.Apply(1, 100, new[] { 10, 11 }, Array.Empty<int>(), 2);

        var change = tracker.Apply(1, 100, Array.Empty<int>(), new[] { 10, 99 }, 1);

        Assert.Equal(new[] { 10 }, change.Removed);
        Assert.False(change.GroupCleared);
        Assert.False(tracker.Contains(1, 10));
        Assert.True(tracker.Contains(1, 11));
    }

    [Fact]
    public void TotalCountZero_ClearsTheGroup()
    {
        var tracker = new NotificationTracker();
        tracker.Apply(1, 100, new[] { 10, 11 }, Array.Empty<int>(), 2);

        // The chat was read on the phone.
        var change = tracker.Apply(1, 100, Array.Empty<int>(), new[] { 10 }, 0);

        Assert.True(change.GroupCleared);
        Assert.Equal(new[] { 10, 11 }, change.Removed.OrderBy(i => i));
        Assert.Empty(change.Added);
        Assert.False(tracker.TryGetChatId(1, out _));
    }

    [Fact]
    public void Reset_ReplacesEverything_AndKnownIdsAreNotNewAfterwards()
    {
        var tracker = new NotificationTracker();
        tracker.Apply(1, 100, new[] { 10 }, Array.Empty<int>(), 1);

        tracker.Reset(new[] { new NotificationTracker.ActiveGroup(2, 200, new[] { 20, 21 }) });

        Assert.False(tracker.Contains(1, 10));
        Assert.True(tracker.Contains(2, 21));
        // Notifications that were active at start-up do not pop up again.
        Assert.Empty(tracker.Apply(2, 200, new[] { 21 }, Array.Empty<int>(), 2).Added);
    }
}

public class NotificationFormatTests
{
    [Fact]
    public void Body_PrefixesSenderOnlyWhenAsked()
    {
        Assert.Equal("Ali: salom", NotificationFormat.Body("Ali ", "salom", showSender: true));
        Assert.Equal("salom", NotificationFormat.Body("Ali", "salom", showSender: false));
        Assert.Equal("salom", NotificationFormat.Body(null, "salom", showSender: true));
    }

    [Fact]
    public void Body_IsOneLineAndShortened()
    {
        Assert.Equal("a b  c", NotificationFormat.Body(null, "a\nb\r\nc", false));

        string body = NotificationFormat.Body(null, new string('x', 500), false);
        Assert.Equal(NotificationFormat.MaxBodyLength, body.Length);
        Assert.EndsWith("…", body);
    }

    [Fact]
    public void TagsAndGroups_RoundTrip()
    {
        Assert.True(NotificationFormat.TryParseId(NotificationFormat.Tag(1234), out int tag));
        Assert.Equal(1234, tag);
        Assert.True(NotificationFormat.TryParseId(NotificationFormat.Group(-5), out int group));
        Assert.Equal(-5, group);
        Assert.False(NotificationFormat.TryParseId("reply-error", out _));
        Assert.True(NotificationFormat.TryParseLong("-1001234567890", out long chat));
        Assert.Equal(-1001234567890, chat);
    }

    [Theory]
    [InlineData("1", true)]
    [InlineData("true", true)]
    [InlineData("0", false)]
    [InlineData(null, false)]
    public void ParseFlag_ReadsToastArgumentsBooleans(string? value, bool expected) =>
        Assert.Equal(expected, NotificationFormat.ParseFlag(value));

    [Theory]
    [InlineData("  rahmat ", "rahmat")]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    [InlineData(5, null)]
    public void ReplyText_TrimsAndRejectsEmpty(object? input, string? expected) =>
        Assert.Equal(expected, NotificationFormat.ReplyText(input));
}
