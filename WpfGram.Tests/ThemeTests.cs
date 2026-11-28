using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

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
    /// A {DynamicResource WgXxx} with a typo fails silently (the element just has no colour), so every Wg
    /// key used in XAML or C# must exist in the token files.
    /// </summary>
    [Fact]
    public void Every_used_token_exists()
    {
        var used = new Regex(@"(?:Resource\s+|ResourceReference\([^,]+,\s*""|FindResource\(""|Brush\(""|"")(Wg[A-Za-z0-9]+)\b");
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
                if (key.StartsWith("WgFontSize") || key.StartsWith("WgFont") || key == "WgSenderName")
                    continue; // typography (Themes/Typography.xaml) and the name prefix used in code
                if (!Light.ContainsKey(key))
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
