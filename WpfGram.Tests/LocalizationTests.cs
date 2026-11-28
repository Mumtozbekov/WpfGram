using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

using WpfGram.Localization;
using WpfGram.Shell;

namespace WpfGram.Tests;

public class PluralTests
{
    [Theory]
    [InlineData(1, PluralCategory.One)]
    [InlineData(21, PluralCategory.One)]
    [InlineData(101, PluralCategory.One)]
    [InlineData(1001, PluralCategory.One)]
    [InlineData(2, PluralCategory.Few)]
    [InlineData(3, PluralCategory.Few)]
    [InlineData(4, PluralCategory.Few)]
    [InlineData(22, PluralCategory.Few)]
    [InlineData(104, PluralCategory.Few)]
    [InlineData(0, PluralCategory.Many)]
    [InlineData(5, PluralCategory.Many)]
    [InlineData(11, PluralCategory.Many)] // 11–14 are "many" although they end in 1–4
    [InlineData(12, PluralCategory.Many)]
    [InlineData(14, PluralCategory.Many)]
    [InlineData(19, PluralCategory.Many)]
    [InlineData(20, PluralCategory.Many)]
    [InlineData(111, PluralCategory.Many)]
    [InlineData(112, PluralCategory.Many)]
    [InlineData(25, PluralCategory.Many)]
    [InlineData(-1, PluralCategory.One)]
    public void Russian(long n, PluralCategory expected) => Assert.Equal(expected, Plural.Russian(n));

    [Theory]
    [InlineData(1, PluralCategory.One)]
    [InlineData(0, PluralCategory.Other)]
    [InlineData(2, PluralCategory.Other)]
    [InlineData(21, PluralCategory.Other)]
    public void English(long n, PluralCategory expected) => Assert.Equal(expected, Plural.English(n));

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    public void Uzbek_always_other(long n) => Assert.Equal(PluralCategory.Other, Plural.For("uz", n));

    [Fact]
    public void For_picks_the_language_rule_and_suffixes_match_resource_keys()
    {
        Assert.Equal(PluralCategory.Few, Plural.For("ru", 3));
        Assert.Equal(PluralCategory.Other, Plural.For("en", 3));
        Assert.Equal("_one", Plural.Suffix(PluralCategory.One));
        Assert.Equal("_few", Plural.Suffix(PluralCategory.Few));
        Assert.Equal("_many", Plural.Suffix(PluralCategory.Many));
        Assert.Equal("_other", Plural.Suffix(PluralCategory.Other));
    }
}

public class RelativeDateTests
{
    private static readonly RelativeDateLabels Labels = new("Today", "Yesterday");
    // Saturday 28 November 2026, 10:00.
    private static readonly DateTime Now = new(2026, 11, 28, 10, 0, 0);
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");
    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    [Fact]
    public void Today_shows_the_time_in_the_culture_clock()
    {
        var t = new DateTime(2026, 11, 28, 14, 5, 0);
        Assert.Equal(t.ToString(En.DateTimeFormat.ShortTimePattern, En), RelativeDate.ForChatList(t, Now, En, Labels));
        Assert.Equal("14:05", RelativeDate.ForChatList(t, Now, Ru, Labels));
        Assert.Equal("Today", RelativeDate.Day(t, Now, Ru, Labels));
    }

    [Fact]
    public void Yesterday_is_the_previous_calendar_day_not_24_hours()
    {
        var lateYesterday = new DateTime(2026, 11, 27, 23, 59, 0);
        Assert.Equal("Yesterday", RelativeDate.ForChatList(lateYesterday, new DateTime(2026, 11, 28, 0, 1, 0), En, Labels));
        Assert.Equal("Yesterday", RelativeDate.Day(lateYesterday, Now, En, Labels));
    }

    [Fact]
    public void Within_a_week_shows_the_capitalized_day_name()
    {
        var monday = new DateTime(2026, 11, 23, 9, 0, 0);
        string abbr = Ru.DateTimeFormat.GetAbbreviatedDayName(DayOfWeek.Monday);
        string full = Ru.DateTimeFormat.GetDayName(DayOfWeek.Monday);
        Assert.Equal(char.ToUpper(abbr[0], Ru) + abbr[1..], RelativeDate.ForChatList(monday, Now, Ru, Labels));
        Assert.Equal(char.ToUpper(full[0], Ru) + full[1..], RelativeDate.Day(monday, Now, Ru, Labels));
        Assert.Equal("Monday", RelativeDate.Day(monday, Now, En, Labels));
    }

    [Fact]
    public void Older_dates_use_the_culture_date_patterns()
    {
        var march = new DateTime(2026, 3, 5, 9, 0, 0);
        var lastYear = new DateTime(2025, 3, 5, 9, 0, 0);
        Assert.Equal("05.03.2026", RelativeDate.ForChatList(march, Now, Ru, Labels));
        Assert.Equal(march.ToString(En.DateTimeFormat.MonthDayPattern, En), RelativeDate.Day(march, Now, En, Labels));
        Assert.Equal(lastYear.ToString(Ru.DateTimeFormat.LongDatePattern, Ru), RelativeDate.Day(lastYear, Now, Ru, Labels));
    }

    [Fact]
    public void Seven_days_ago_is_a_date_not_a_weekday()
    {
        var weekAgo = new DateTime(2026, 11, 21, 9, 0, 0);
        Assert.Equal("21.11.2026", RelativeDate.ForChatList(weekAgo, Now, Ru, Labels));
    }

    [Fact]
    public void Future_dates_count_as_today()
    {
        var soon = new DateTime(2026, 11, 29, 1, 0, 0); // device clock behind Telegram's
        Assert.Equal("Today", RelativeDate.Day(soon, Now, En, Labels));
    }

    [Fact]
    public void DayAndTime_joins_both()
    {
        var t = new DateTime(2026, 11, 27, 14, 5, 0);
        Assert.Equal("Yesterday, 14:05", RelativeDate.DayAndTime(t, Now, Ru, Labels));
    }
}

public class LanguagesTests
{
    [Theory]
    [InlineData(null, "uz", "uz")] // first start: Windows language
    [InlineData(null, "ru", "ru")]
    [InlineData(null, "de", "en")] // not translated: English
    [InlineData(null, null, "en")]
    [InlineData("ru", "uz", "ru")] // the saved choice wins
    [InlineData("xx", "ru", "ru")] // a broken saved value is ignored
    [InlineData(null, " UZ ", "uz")]
    public void Resolve(string? saved, string? system, string expected) =>
        Assert.Equal(expected, Languages.Resolve(saved, system));

    [Fact]
    public void Cultures_exist_and_uzbek_is_latin()
    {
        foreach (var language in Languages.All)
            Assert.NotNull(CultureInfo.GetCultureInfo(language.CultureName));
        Assert.Equal("uz-Latn-UZ", Languages.Get("uz").CultureName);
        Assert.Equal("en", Languages.Get("unknown").Code);
    }
}

public class SettingsServiceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wpfgram-tests-" + Guid.NewGuid().ToString("N"));

    public SettingsServiceTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Update_saves_and_raises_Changed_with_old_and_new()
    {
        string path = Path.Combine(_dir, "settings.json");
        var service = new SettingsService(path);
        (AppSettings Old, AppSettings New)? seen = null;
        service.Changed += (o, n) => seen = (o, n);

        service.Update(s => s.Theme = AppTheme.Light);

        Assert.NotNull(seen);
        Assert.Equal(AppTheme.Dark, seen!.Value.Old.Theme);
        Assert.Equal(AppTheme.Light, seen.Value.New.Theme);
        Assert.Equal(AppTheme.Light, new SettingsService(path).Current.Theme); // persisted
        Assert.Contains("\"Light\"", File.ReadAllText(path)); // enums as names, readable
    }

    [Fact]
    public void Update_without_a_change_does_not_raise_or_write()
    {
        string path = Path.Combine(_dir, "settings.json");
        var service = new SettingsService(path);
        int raised = 0;
        service.Changed += (_, _) => raised++;

        service.Update(s => s.CloseToTray = true); // already the default

        Assert.Equal(0, raised);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void Current_is_a_copy()
    {
        var service = new SettingsService(Path.Combine(_dir, "settings.json"));
        service.Current.Language = "ru";
        Assert.Null(service.Current.Language);
    }

    [Theory]
    [InlineData(MessageTextSize.Small, 13)]
    [InlineData(MessageTextSize.Normal, 15)]
    [InlineData(MessageTextSize.Large, 17)]
    public void Text_sizes(MessageTextSize size, double expected) => Assert.Equal(expected, AppSettings.FontSizeFor(size));
}

/// <summary>Checks the three .resx files against each other and against the code that uses them.</summary>
public class ResourceFileTests
{
    private static readonly string Root = FindRoot();
    private static readonly string ResourceDir = Path.Combine(Root, "WpfGram", "Resources");

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "WpfGram.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("WpfGram.sln not found above the test folder.");
    }

    private static Dictionary<string, (string Value, string? Comment)> Load(string file) =>
        XDocument.Load(Path.Combine(ResourceDir, file)).Root!.Elements("data").ToDictionary(
            d => (string)d.Attribute("name")!,
            d => ((string?)d.Element("value") ?? "", (string?)d.Element("comment")));

    private static readonly Dictionary<string, (string Value, string? Comment)> En = Load("Strings.resx");
    private static readonly Dictionary<string, (string Value, string? Comment)> Uz = Load("Strings.uz.resx");
    private static readonly Dictionary<string, (string Value, string? Comment)> Ru = Load("Strings.ru.resx");

    private static readonly string[] PluralSuffixes = { "_one", "_few", "_many", "_other" };

    private static bool IsPlural(string key) => PluralSuffixes.Any(key.EndsWith);

    private static string PluralBase(string key) => key[..key.LastIndexOf('_')];

    [Fact]
    public void Every_language_has_every_plain_key()
    {
        var plain = En.Keys.Where(k => !IsPlural(k)).ToHashSet();
        Assert.Empty(plain.Except(Uz.Keys));
        Assert.Empty(plain.Except(Ru.Keys));
        Assert.Empty(Uz.Keys.Where(k => !IsPlural(k)).Except(plain));
        Assert.Empty(Ru.Keys.Where(k => !IsPlural(k)).Except(plain));
    }

    [Fact]
    public void Plural_keys_have_the_forms_each_language_needs()
    {
        var bases = En.Keys.Concat(Uz.Keys).Concat(Ru.Keys).Where(IsPlural).Select(PluralBase).Distinct();
        foreach (string b in bases)
        {
            Assert.True(En.ContainsKey(b + "_one") && En.ContainsKey(b + "_other"), $"en: {b}_one/_other");
            Assert.True(Uz.ContainsKey(b + "_other"), $"uz: {b}_other");
            Assert.True(Ru.ContainsKey(b + "_one") && Ru.ContainsKey(b + "_few") && Ru.ContainsKey(b + "_many"), $"ru: {b}_one/_few/_many");
        }
    }

    // {0}, {1}... must match, or string.Format throws (or drops a value) in one language only.
    [Fact]
    public void Placeholders_match_english()
    {
        static string Holes(string s) => string.Join(",", Regex.Matches(s, @"\{(\d+)\}").Select(m => m.Groups[1].Value).Distinct().OrderBy(x => x));
        foreach (var (key, (value, _)) in En)
        {
            string expected = Holes(value);
            string pluralBase = IsPlural(key) ? PluralBase(key) : key;
            foreach (var (name, other) in new[] { ("uz", Uz), ("ru", Ru) })
            {
                foreach (var otherKey in other.Keys.Where(k => k == key || (IsPlural(k) && PluralBase(k) == pluralBase)))
                    Assert.True(expected == Holes(other[otherKey].Value), $"{name}:{otherKey} has {{{Holes(other[otherKey].Value)}}}, en:{key} has {{{expected}}}");
            }
        }
    }

    [Fact]
    public void No_empty_values_and_CHECK_marks_only_in_uzbek()
    {
        Assert.DoesNotContain(En.Concat(Uz).Concat(Ru), kv => string.IsNullOrWhiteSpace(kv.Value.Value));
        Assert.DoesNotContain(En.Concat(Ru), kv => kv.Value.Comment == "CHECK");
    }

    private static IEnumerable<string> SourceFiles() =>
        Directory.EnumerateFiles(Path.Combine(Root, "WpfGram"), "*.*", SearchOption.AllDirectories)
            .Where(f => (f.EndsWith(".cs") || f.EndsWith(".xaml"))
                        && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));

    // Every key-looking literal in the code ("Prefix_Name" with a prefix the resources use).
    private static HashSet<string> UsedKeys()
    {
        var prefixes = En.Keys.Select(k => k[..k.IndexOf('_')]).ToHashSet();
        var used = new HashSet<string>();
        foreach (string file in SourceFiles())
        {
            string text = File.ReadAllText(file);
            // XAML: only {loc:Tr Key} (attribute values like event handler names look like keys too).
            string pattern = file.EndsWith(".xaml") ? @"\{loc:Tr (\w+)\}" : @"""([A-Z][A-Za-z]+_[A-Za-z]+)""";
            foreach (Match m in Regex.Matches(text, pattern))
            {
                string key = m.Groups[1].Value;
                if (prefixes.Contains(key[..key.IndexOf('_')]))
                    used.Add(key);
            }
        }
        return used;
    }

    [Fact]
    public void Every_key_used_in_code_exists()
    {
        var missing = UsedKeys().Where(k => !En.ContainsKey(k) && !En.ContainsKey(k + "_other")).ToList();
        Assert.True(missing.Count == 0, "Missing in Strings.resx: " + string.Join(", ", missing));
    }

    [Fact]
    public void Every_key_is_used()
    {
        var used = UsedKeys();
        var unused = En.Keys.Where(k => !used.Contains(IsPlural(k) ? PluralBase(k) : k)).ToList();
        Assert.True(unused.Count == 0, "Not used anywhere: " + string.Join(", ", unused));
    }
}
