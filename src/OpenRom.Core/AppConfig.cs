// OpenROM — Universal ROM Compression Suite
// C# port of the Dart core by M5 Dev | GPL v3

using System.Text.Encodings.Web;
using System.Text.Json;

namespace OpenRom.Core;

public static class AppConfig
{
    public const string AppName = "OpenROM";

    /// <summary>Environment variable that relocates the config folder (portable installs).</summary>
    public const string ConfigDirectoryVariable = "OPENROM_CONFIG_DIR";

    private static readonly object Gate = new();
    private static Dictionary<string, string>? _configCache;
    private static string? _configDirectoryOverride;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        IndentSize = 4,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Tool key -> bundled Windows executable name.</summary>
    public static readonly IReadOnlyDictionary<string, string> ToolFileNames = new Dictionary<string, string>
    {
        ["chdman"] = "chdman.exe",
        ["ecm"] = "ecm.exe",
        ["unecm"] = "unecm.exe",
        ["maxcso"] = "maxcso.exe",
        ["extract-xiso"] = "extract-xiso.exe",
        ["nodtool"] = "nodtool.exe",
        ["xdelta3"] = "xdelta3.exe",
        ["nkit"] = "nkit.exe",
        ["saturn-patcher"] = "saturn-patcher.exe",
        ["xgdtool"] = "XGDTool.exe",
    };

    /// <summary>
    /// Replaces the default %APPDATA%\OpenROM location (config.json, logs, dats).
    /// Meant for tests and portable installs.
    /// </summary>
    public static string? ConfigDirectoryOverride
    {
        get => _configDirectoryOverride;
        set
        {
            lock (Gate)
            {
                _configDirectoryOverride = value;
                _configCache = null;
            }
        }
    }

    public static string GetConfigDirectory()
    {
        string path;
        if (!string.IsNullOrEmpty(_configDirectoryOverride))
        {
            path = _configDirectoryOverride;
        }
        else if (Environment.GetEnvironmentVariable(ConfigDirectoryVariable) is { Length: > 0 } fromEnvironment)
        {
            path = fromEnvironment;
        }
        else
        {
            var baseDir = Environment.GetEnvironmentVariable("APPDATA")
                ?? Environment.GetEnvironmentVariable("USERPROFILE")
                ?? string.Empty;
            path = Path.Combine(baseDir, AppName);
        }
        Directory.CreateDirectory(path);
        return path;
    }

    public static string ConfigFile => Path.Combine(GetConfigDirectory(), "config.json");

    public static string GetDefaultBundledPath(string tool)
    {
        var baseDir = FindAssetsBaseDirectory();

        if (tool == "nkit")
        {
            var nested = Path.Combine(baseDir, "assets", "windows", "nkit", "nkit.exe");
            if (File.Exists(nested)) return nested;
        }

        var fileName = ToolFileNames.TryGetValue(tool, out var known) ? known : $"{tool}.exe";
        var bundled = Path.Combine(baseDir, "assets", "windows", fileName);
        if (File.Exists(bundled)) return bundled;

        // Not bundled: rely on PATH
        return ToolFileNames.TryGetValue(tool, out var fallback) ? fallback : tool;
    }

    private static string FindAssetsBaseDirectory()
    {
        var exeDir = AppContext.BaseDirectory.TrimEnd('\\', '/');
        var cwd = Directory.GetCurrentDirectory();

        if (Directory.Exists(Path.Combine(exeDir, "assets"))) return exeDir;
        if (Directory.Exists(Path.Combine(cwd, "assets"))) return cwd;

        // The Dart original walks 3 levels up; 6 reaches the solution root from
        // src\<project>\bin\<config>\<tfm>, so tools dropped in <solution>\assets
        // are found when running from Visual Studio.
        var current = new DirectoryInfo(exeDir);
        for (var i = 0; i < 6 && current != null; i++)
        {
            if (Directory.Exists(Path.Combine(current.FullName, "assets"))) return current.FullName;
            current = current.Parent;
        }
        return cwd;
    }

    public static Dictionary<string, string> LoadConfig()
    {
        lock (Gate)
        {
            if (_configCache != null) return _configCache;

            var file = ConfigFile;
            if (File.Exists(file))
            {
                try
                {
                    var config = new Dictionary<string, string>();
                    using var doc = JsonDocument.Parse(File.ReadAllText(file));
                    foreach (var prop in doc.RootElement.EnumerateObject())
                    {
                        config[prop.Name] = prop.Value.ValueKind == JsonValueKind.String
                            ? prop.Value.GetString() ?? string.Empty
                            : prop.Value.GetRawText();
                    }
                    foreach (var key in ToolFileNames.Keys)
                    {
                        config.TryAdd(key, string.Empty);
                    }
                    _configCache = config;
                    return _configCache;
                }
                catch
                {
                    // Corrupt config: fall back to defaults
                }
            }

            _configCache = ToolFileNames.Keys.ToDictionary(k => k, _ => string.Empty);
            return _configCache;
        }
    }

    public static bool SaveConfig(IReadOnlyDictionary<string, string> config)
    {
        lock (Gate)
        {
            try
            {
                File.WriteAllText(ConfigFile, JsonSerializer.Serialize(config, JsonOptions));
                _configCache = null;
                return true;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"[OpenROM] Warning: Could not save config: {e.Message}");
                return false;
            }
        }
    }

    public static string GetToolPath(string tool)
    {
        var config = LoadConfig();
        var val = config.TryGetValue(tool, out var v) ? v : string.Empty;
        if (val.Length > 0 && (File.Exists(val) || Path.IsPathFullyQualified(val)))
        {
            return val;
        }
        return GetDefaultBundledPath(tool);
    }
}
