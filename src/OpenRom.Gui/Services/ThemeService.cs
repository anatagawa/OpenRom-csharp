// OpenROM — Universal ROM Compression Suite
// C# port of the Flutter GUI by M5 Dev | GPL v3

using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using OpenRom.Core;

namespace OpenRom.Gui.Services;

public sealed record ThemeConfig
{
    public string Name { get; init; } = "Gaming Dashboard";
    public Color Background { get; init; } = Hex("#0d0d0d");
    public Color Surface { get; init; } = Hex("#1a1a1a");
    public Color Accent { get; init; } = Hex("#e94560");
    public Color TextPrimary { get; init; } = Hex("#ffffff");
    public Color TextSecondary { get; init; } = Hex("#a0a0b0");
    public Color SidebarBg { get; init; } = Hex("#111111");
    public Color CardBg { get; init; } = Hex("#1e1e1e");
    public Color TerminalBg { get; init; } = Hex("#0a0a0a");
    public Color TerminalText { get; init; } = Hex("#00e676");
    public string FontFamily { get; init; } = "Inter";
    public double BorderRadius { get; init; } = 12;
    public string Layout { get; init; } = "sidebar_left";

    public static Color Hex(string hex, Color? fallback = null)
    {
        var digits = hex.TrimStart('#');
        if (digits.Length == 6 &&
            uint.TryParse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
        {
            return Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        }
        return fallback ?? Colors.Magenta;
    }

    public static string ToHex(Color c) => $"#{c.R:x2}{c.G:x2}{c.B:x2}";

    public static ThemeConfig FromJson(JsonElement json)
    {
        var d = new ThemeConfig();
        string Str(string key, string fallback) =>
            json.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : fallback;
        Color Col(string key, Color fallback) => Hex(Str(key, ToHex(fallback)), fallback);

        return new ThemeConfig
        {
            Name = Str("name", "Custom Theme"),
            Background = Col("background", d.Background),
            Surface = Col("surface", d.Surface),
            Accent = Col("accent", d.Accent),
            TextPrimary = Col("text_primary", d.TextPrimary),
            TextSecondary = Col("text_secondary", d.TextSecondary),
            SidebarBg = Col("sidebar_bg", d.SidebarBg),
            CardBg = Col("card_bg", d.CardBg),
            TerminalBg = Col("terminal_bg", d.TerminalBg),
            TerminalText = Col("terminal_text", d.TerminalText),
            FontFamily = Str("font_family", "Sans-Serif"),
            BorderRadius = json.TryGetProperty("border_radius", out var r) && r.TryGetDouble(out var radius) ? radius : 12,
            Layout = Str("layout", "sidebar_left"),
        };
    }

    public Dictionary<string, object> ToJson() => new()
    {
        ["name"] = Name,
        ["background"] = ToHex(Background),
        ["surface"] = ToHex(Surface),
        ["accent"] = ToHex(Accent),
        ["text_primary"] = ToHex(TextPrimary),
        ["text_secondary"] = ToHex(TextSecondary),
        ["sidebar_bg"] = ToHex(SidebarBg),
        ["card_bg"] = ToHex(CardBg),
        ["terminal_bg"] = ToHex(TerminalBg),
        ["terminal_text"] = ToHex(TerminalText),
        ["font_family"] = FontFamily,
        ["border_radius"] = BorderRadius,
        ["layout"] = Layout,
    };
}

/// <summary>Loads the bundled and custom themes and publishes the current one as application resources.</summary>
public sealed partial class ThemeService
{
    private static readonly string[] BundledThemes = ["default", "cyberpunk", "terminal", "minimal"];

    public static ThemeService Instance { get; } = new();

    public ThemeConfig Current { get; private set; } = new();
    public List<ThemeConfig> Available { get; private set; } = [];

    /// <summary>Raised after the current theme or the list of themes changed.</summary>
    public event Action? Changed;

    [GeneratedRegex("[^a-z0-9_]")]
    private static partial Regex UnsafeFileCharsRegex();

    public void Init()
    {
        LoadThemes();
        var saved = Prefs.GetString("selected_theme");
        var theme = Available.FirstOrDefault(t => string.Equals(t.Name, saved, StringComparison.OrdinalIgnoreCase))
            ?? Available[0];
        Apply(theme);
    }

    public void LoadThemes()
    {
        var themes = new List<ThemeConfig>();
        var assembly = Assembly.GetExecutingAssembly();

        foreach (var name in BundledThemes)
        {
            try
            {
                using var stream = assembly.GetManifestResourceStream($"OpenRom.Gui.Assets.themes.{name}.json")!;
                using var doc = JsonDocument.Parse(stream);
                themes.Add(ThemeConfig.FromJson(doc.RootElement));
            }
            catch
            {
                // A broken bundled theme is simply not offered
            }
        }
        if (themes.Count == 0) themes.Add(new ThemeConfig());

        // User-saved custom themes
        try
        {
            foreach (var file in Directory.EnumerateFiles(AppConfig.GetConfigDirectory(), "custom_*.json"))
            {
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(file));
                    var custom = ThemeConfig.FromJson(doc.RootElement);
                    if (themes.All(t => t.Name != custom.Name)) themes.Add(custom);
                }
                catch
                {
                    // Skip unreadable custom theme
                }
            }
        }
        catch
        {
            // Config directory not accessible
        }

        Available = themes;
        Changed?.Invoke();
    }

    /// <summary>Saves a custom theme as <c>custom_&lt;sanitized_name&gt;.json</c> in the config directory.</summary>
    public void SaveCustomTheme(ThemeConfig theme)
    {
        var safeName = UnsafeFileCharsRegex().Replace(theme.Name.ToLowerInvariant(), "_");
        var file = Path.Combine(AppConfig.GetConfigDirectory(), $"custom_{safeName}.json");
        File.WriteAllText(file, JsonSerializer.Serialize(theme.ToJson()));
        LoadThemes();
    }

    public void SetTheme(ThemeConfig theme)
    {
        Apply(theme);
        Prefs.Set("selected_theme", theme.Name);
    }

    private void Apply(ThemeConfig t)
    {
        Current = t;
        var res = Application.Current.Resources;

        void Brush(string key, Color color, double alpha = 1)
        {
            var brush = new SolidColorBrush(Color.FromArgb((byte)Math.Round(alpha * 255), color.R, color.G, color.B));
            brush.Freeze();
            res[key] = brush;
        }

        Brush("Bg", t.Background);
        Brush("Surface", t.Surface);
        Brush("Accent", t.Accent);
        Brush("AccentSoft", t.Accent, 0.2);
        Brush("AccentFaint", t.Accent, 0.3);
        Brush("AccentLine", t.Accent, 0.5);
        Brush("Text", t.TextPrimary);
        Brush("Text2", t.TextSecondary);
        Brush("Line", t.TextSecondary, 0.2);
        Brush("SidebarBg", t.SidebarBg);
        Brush("CardBg", t.CardBg);
        Brush("TermBg", t.TerminalBg);
        Brush("TermText", t.TerminalText);

        res["AccentColor"] = t.Accent;
        res["Radius"] = new CornerRadius(t.BorderRadius);
        res["RadiusSmall"] = new CornerRadius(t.BorderRadius / 2);
        res["AppFont"] = new FontFamily($"{t.FontFamily}, Segoe UI");

        Changed?.Invoke();
    }
}
