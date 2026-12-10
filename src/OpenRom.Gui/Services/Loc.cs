// OpenROM — Universal ROM Compression Suite
// C# port of the Flutter GUI by M5 Dev | GPL v3

using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Windows.Data;
using System.Windows.Markup;

namespace OpenRom.Gui.Services;

/// <summary>Translations, read from the original project's .arb files.</summary>
public sealed class Loc : INotifyPropertyChanged
{
    public static readonly IReadOnlyList<KeyValuePair<string, string>> SupportedLanguages =
    [
        new("en", "English"),
        new("ar", "العربية"),
        new("es", "Español"),
        new("fr", "Français"),
        new("ja", "日本語"),
        new("pt", "Português"),
    ];

    public static Loc Instance { get; } = new();

    private readonly Dictionary<string, string> _fallback = Load("en");
    private Dictionary<string, string> _current;
    private string _language = "en";

    public event PropertyChangedEventHandler? PropertyChanged;

    private Loc() => _current = _fallback;

    public string Language
    {
        get => _language;
        set
        {
            if (value == _language || SupportedLanguages.All(l => l.Key != value)) return;
            _language = value;
            _current = value == "en" ? _fallback : Load(value);
            Prefs.Set("locale", value);
            // "Item[]" refreshes every {l:T} binding at once
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(Binding.IndexerName));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Language)));
        }
    }

    public bool IsRightToLeft => _language == "ar";

    public string this[string key] =>
        _current.TryGetValue(key, out var text) ? text : _fallback.GetValueOrDefault(key, key);

    /// <summary>Text with its <c>{name}</c> placeholders filled in.</summary>
    public string Format(string key, params (string Name, object Value)[] args)
    {
        var text = this[key];
        foreach (var (name, value) in args)
        {
            text = text.Replace($"{{{name}}}", Convert.ToString(value, CultureInfo.InvariantCulture));
        }
        return text;
    }

    /// <summary>Restores the saved language, or picks the Windows display language when supported.</summary>
    public void Init()
    {
        var code = Prefs.GetString("locale") ?? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        if (SupportedLanguages.Any(l => l.Key == code) && code != _language)
        {
            _language = code;
            _current = Load(code);
        }
    }

    private static Dictionary<string, string> Load(string code)
    {
        var result = new Dictionary<string, string>();
        try
        {
            using var stream = Assembly.GetExecutingAssembly()
                .GetManifestResourceStream($"OpenRom.Gui.Assets.l10n.{code}.json")!;
            using var doc = JsonDocument.Parse(stream);
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                // "@key" entries are placeholder metadata
                if (!prop.Name.StartsWith('@') && prop.Value.ValueKind == JsonValueKind.String)
                {
                    result[prop.Name] = prop.Value.GetString()!;
                }
            }
        }
        catch
        {
            // Missing translation file: keys fall back to English
        }
        return result;
    }
}

/// <summary><c>{l:T key}</c>: a translated string that follows language changes.</summary>
[MarkupExtensionReturnType(typeof(object))]
public sealed class TExtension(string key) : MarkupExtension
{
    public string Key { get; } = key;

    /// <summary>Upper-cases the text (button labels).</summary>
    public bool Upper { get; set; }

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        var binding = new Binding($"[{Key}]") { Source = Loc.Instance, Mode = BindingMode.OneWay };
        if (Upper) binding.Converter = UpperConverter.Instance;
        return binding.ProvideValue(serviceProvider);
    }

    private sealed class UpperConverter : IValueConverter
    {
        public static readonly UpperConverter Instance = new();

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            (value as string)?.ToUpper(CultureInfo.CurrentUICulture) ?? string.Empty;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
