// OpenROM — Universal ROM Compression Suite
// C# port of the Dart core by M5 Dev | GPL v3

using System.Globalization;

namespace OpenRom.Core;

public static class Logger
{
    private static readonly object Gate = new();

    /// <summary>When false, messages only go to the daily log file.</summary>
    public static bool EchoToConsole { get; set; } = true;

    public static void Log(string message)
    {
        var now = DateTime.Now.ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff", CultureInfo.InvariantCulture);
        var formattedMsg = $"[{now}] {message}";

        lock (Gate)
        {
            if (EchoToConsole) Console.WriteLine(formattedMsg);

            try
            {
                var logDir = Path.Combine(AppConfig.GetConfigDirectory(), "logs");
                Directory.CreateDirectory(logDir);
                var logFile = Path.Combine(logDir, $"openrom_{now[..10]}.log");
                File.AppendAllText(logFile, formattedMsg + "\n");
            }
            catch
            {
                // Ignore logging failures
            }
        }
    }
}
