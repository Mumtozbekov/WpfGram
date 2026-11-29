using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

using WpfGram.Utils;

namespace WpfGram.Tests;

/// <summary>Themes/Colors.Light.xaml and Colors.Dark.xaml: same keys, readable pairs, no unknown keys used.</summary>
public class ThemeTokenTests
{
    private static readonly string Root = FindRoot();
    private static readonly string AppDir = Path.Combine(Root, "WpfGram");
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "WpfGram.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("WpfGram.sln not found above the test folder.");
    }

    /// <summary>key → element name (Color / SolidColorBrush / ...) and its colour text.</summary>
    private static Dictionary<string, (string Kind, string Value)> Load(string theme) =>
        XDocument.Load(Path.Combine(AppDir, "Themes", $"Colors.{theme}.xaml")).Root!.Elements()
            .ToDictionary(
                e => (string)e.Attribute(X + "Key")!,
                e => (e.Name.LocalName, (string?)e.Attribute("Color") ?? e.Value.Trim()));

    private static readonly Dictionary<string, (string Kind, string Value)> Light = Load("Light");
    private static readonly Dictionary<string, (string Kind, string Value)> Dark = Load("Dark");

    [Fact]
    public void Both_themes_have_the_same_keys_and_kinds()
    {
        Assert.Equal(Light.Keys.OrderBy(k => k), Dark.Keys.OrderBy(k => k));
        foreach (var (key, value) in Light)
            Assert.Equal(value.Kind, Dark[key].Kind);
    }

    [Fact]
    public void Every_brush_has_its_color()
    {
        foreach (var (key, value) in Light.Where(p => p.Value.Kind == "SolidColorBrush"))
        {
            if (key == "WgSelectedHover")
                continue; // WgSelected at 50% opacity
            Assert.True(Light.ContainsKey(key + "Color"), $"{key}Color missing");
            Assert.Equal(Light[key + "Color"].Value, value.Value);
        }
    }

    [Fact]
    public void Design_table_values_are_kept()
    {
        Assert.Equal("#1F6FE5", Light["WgAccentColor"].Value);
        Assert.Equal("#2D6BDB", Dark["WgAccentColor"].Value);
        Assert.Equal("#0B0F14", Dark["WgChatBgColor"].Value);
        Assert.Equal("#B91C1C", Light["WgSenderName7Color"].Value);
        Assert.Equal("#FF7A7A", Dark["WgSenderName7Color"].Value);
    }

    // Text pairs of the design, WCAG AA for normal text (4.5:1).
    [Theory]
    [InlineData("WgText", "WgListBg")]
    [InlineData("WgText", "WgBubbleIn")]
    [InlineData("WgText", "WgBubbleOut")]
    [InlineData("WgText", "WgSelected")]
    [InlineData("WgTextMuted", "WgListBg")]
    [InlineData("WgTextMuted", "WgSelected")]
    [InlineData("WgMeta", "WgBubbleIn")]
    [InlineData("WgBubbleOutMeta", "WgBubbleOut")]
    [InlineData("WgAccentText", "WgListBg")]
    [InlineData("WgAccentText", "WgRailSelected")]
    [InlineData("WgDanger", "WgListBg")]
    [InlineData("WgPillText", "WgPill")]
    [InlineData("WgCodeText", "WgCodeBg")]
    [InlineData("WgOnAccent", "WgAccent")]
    public void Text_pairs_are_readable_in_both_themes(string text, string background)
    {
        foreach (var (name, theme) in new[] { ("Light", Light), ("Dark", Dark) })
        {
            double ratio = Contrast(theme[text + "Color"].Value, theme[background + "Color"].Value);
            Assert.True(ratio >= 4.5, $"{name}: {text} on {background} = {ratio:F2}:1");
        }
    }

    [Fact]
    public void Sender_names_are_readable_on_incoming_bubbles()
    {
        for (int i = 1; i <= 7; i++)
        {
            foreach (var (name, theme) in new[] { ("Light", Light), ("Dark", Dark) })
            {
                double ratio = Contrast(theme[$"WgSenderName{i}Color"].Value, theme["WgBubbleInColor"].Value);
                Assert.True(ratio >= 4.5, $"{name}: WgSenderName{i} = {ratio:F2}:1");
            }
        }
    }

    /// <summary>
    /// All resources share one namespace: a style named like a colour token would replace the brush
    /// (Controls.xaml is merged later) and crash any Background="{DynamicResource ...}" that uses it.
    /// </summary>
    [Fact]
    public void Style_and_typography_keys_do_not_reuse_token_keys()
    {
        foreach (string file in new[] { "Typography.xaml", "Controls.xaml" })
        {
            foreach (var e in XDocument.Load(Path.Combine(AppDir, "Themes", file)).Root!.Elements())
            {
                if ((string?)e.Attribute(X + "Key") is { } key)
                    Assert.False(Light.ContainsKey(key), $"{file}: {key} is also a colour token");
            }
        }
    }

    /// <summary>
    /// A {DynamicResource WgXxx} with a typo fails silently (the element just has no colour), so every Wg
    /// key used in XAML or C# must exist in the token, typography or style files.
    /// </summary>
    [Fact]
    public void Every_used_token_exists()
    {
        var used = new Regex(@"(?:Resource\s+|ResourceReference\([^,]+,\s*""|FindResource\(""|Brush\(""|"")(Wg[A-Za-z0-9]+)\b");
        // Colour tokens, typography and the shared styles.
        var known = new HashSet<string>(Light.Keys);
        foreach (string file in new[] { "Typography.xaml", "Controls.xaml" })
        {
            foreach (var e in XDocument.Load(Path.Combine(AppDir, "Themes", file)).Root!.Elements())
            {
                if ((string?)e.Attribute(X + "Key") is { } key)
                    known.Add(key);
            }
        }
        var missing = new List<string>();
        foreach (var file in Directory.EnumerateFiles(AppDir, "*.*", SearchOption.AllDirectories)
                     .Where(f => f.EndsWith(".xaml") || f.EndsWith(".cs"))
                     .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                              && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                              && !Path.GetFileName(f).StartsWith("Colors.")))
        {
            foreach (Match m in used.Matches(File.ReadAllText(file)))
            {
                string key = m.Groups[1].Value;
                if (key is "WgSenderName" or "WgFontSize")
                    continue; // prefixes: PeerColor adds the number, AppearanceService scans WgFontSize*
                if (!known.Contains(key))
                    missing.Add($"{Path.GetRelativePath(AppDir, file)}: {key}");
            }
        }
        Assert.Empty(missing);
    }

    internal static double Contrast(string a, string b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    private static double Luminance(string hex)
    {
        hex = hex.TrimStart('#');
        if (hex.Length == 8)
            hex = hex[2..]; // opaque colours only in the pairs above
        double Channel(int i)
        {
            double c = int.Parse(hex.Substring(i, 2), NumberStyles.HexNumber) / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(0) + 0.7152 * Channel(2) + 0.0722 * Channel(4);
    }
}

public class PeerColorTests
{
    [Theory]
    [InlineData(0L, 0)]
    [InlineData(7L, 0)]
    [InlineData(8L, 1)]
    [InlineData(123456789L, 123456789 % 7)]
    public void User_ids_use_id_mod_7(long userId, int expected)
    {
        Assert.Equal(expected, PeerColor.Index(userId));
        Assert.Equal((int)Math.Abs(userId % 7), PeerColor.Index(userId));
    }

    [Fact]
    public void Basic_group_uses_its_bare_chat_id()
    {
        // TDLib chat id of basic group 12345 is -12345.
        Assert.Equal(12345L, PeerColor.BareId(-12345));
        Assert.Equal((int)(12345 % 7), PeerColor.Index(-12345));
    }

    [Fact]
    public void Supergroup_and_channel_use_the_bare_channel_id()
    {
        // TDLib chat id of channel 1234567890 is -1001234567890.
        Assert.Equal(1234567890L, PeerColor.BareId(-1001234567890));
        Assert.Equal((int)(1234567890 % 7), PeerColor.Index(-1001234567890));
        // The largest channel id TDLib allows (10^12 - 2^31 - 1).
        Assert.Equal(997852516351L, PeerColor.BareId(-1997852516351));
    }

    [Fact]
    public void Secret_chat_ids_stay_in_range()
    {
        int index = PeerColor.Index(-2000000000000 + 42);
        Assert.InRange(index, 0, PeerColor.Count - 1);
    }

    [Fact]
    public void Avatar_and_name_of_the_same_peer_have_the_same_hue()
    {
        // accent index -> avatar colour, sender-name token: red, orange, violet, green, cyan, blue, pink.
        string[] expectedNames = { "WgSenderName7", "WgSenderName1", "WgSenderName2", "WgSenderName4",
                                   "WgSenderName6", "WgSenderName3", "WgSenderName5" };
        for (long id = 0; id < 7; id++)
            Assert.Equal(expectedNames[id], PeerColor.SenderNameKey(id));
        Assert.Equal(7, PeerColor.AvatarColors.Distinct().Count());
    }

    [Fact]
    public void White_letter_is_readable_on_every_avatar()
    {
        // AA for large text (the letter is one big glyph) is 3:1. The design's orange #B87326 is the
        // lowest at 3.81:1; the others are above 4.5:1.
        foreach (string color in PeerColor.AvatarColors)
        {
            double ratio = ThemeTokenTests.Contrast("#FFFFFF", color);
            Assert.True(ratio >= 3.0, $"{color}: {ratio:F2}:1");
        }
    }
}
