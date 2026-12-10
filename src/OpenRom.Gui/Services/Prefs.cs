// OpenROM — Universal ROM Compression Suite
// C# port of the Flutter GUI by M5 Dev | GPL v3

using System.IO;
using System.Text.Json;
using OpenRom.Core;

namespace OpenRom.Gui.Services;

/// <summary>User preferences (the SharedPreferences of the original), stored in prefs.json.</summary>
public static class Prefs
{
    private static readonly object Gate = new();
    private static Dictionary<string, string>? _values;

    private static string FilePath => Path.Combine(AppConfig.GetConfigDirectory(), "prefs.json");

    private static Dictionary<string, string> Values
    {
        get
        {
            if (_values != null) return _values;
            try
            {
                _values = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(FilePath));
            }
            catch
            {
                // Missing or corrupt file: start from defaults
            }
            return _values ??= [];
        }
    }

    public static string? GetString(string key)
    {
        lock (Gate) return Values.TryGetValue(key, out var value) ? value : null;
    }

    public static bool GetBool(string key, bool fallback = false) =>
        bool.TryParse(GetString(key), out var value) ? value : fallback;

    public static void Set(string key, string value)
    {
        lock (Gate)
        {
            Values[key] = value;
            try
            {
                File.WriteAllText(FilePath, JsonSerializer.Serialize(Values, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch
            {
                // Preferences are best-effort
            }
        }
    }

    public static void Set(string key, bool value) => Set(key, value ? "true" : "false");
}
