// OpenROM — Runtime version reader
// C# port of the Dart core by M5 Dev | GPL v3

namespace OpenRom.Core;

public static class VersionReader
{
    /// <summary>
    /// Reads the VERSION file bundled next to the executable.
    /// Falls back to the version compiled into the application.
    /// </summary>
    public static string ReadAppVersion()
    {
        try
        {
            var versionFile = Path.Combine(AppContext.BaseDirectory, "VERSION");
            if (File.Exists(versionFile))
            {
                return File.ReadAllText(versionFile).Trim();
            }
            // Fallback: try relative to CWD (dev mode)
            if (File.Exists("VERSION"))
            {
                return File.ReadAllText("VERSION").Trim();
            }
        }
        catch
        {
            // Unreadable VERSION file
        }

        // No VERSION file (e.g. a single-file publish copied on its own): use the version
        // compiled into the application
        return System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "unknown";
    }
}
