// OpenROM — Universal ROM Compression Suite
// C# port of the Dart core by M5 Dev | GPL v3

using OpenRom.Core.Internal;

namespace OpenRom.Core;

public static class Validator
{
    public static bool VerifyChd(string chdPath, Action<string>? onLog = null)
    {
        var logCb = onLog ?? Logger.Log;
        if (!File.Exists(chdPath))
        {
            logCb($"[ERROR] CHD file not found: {chdPath}");
            return false;
        }

        var chdmanPath = Detector.GetChdmanPath();
        logCb($"[VERIFY] Running chdman verify on {chdPath}...");

        try
        {
            var result = ProcessRunner.Run(chdmanPath, ["verify", "-i", chdPath]);
            var output = $"{result.StdOut}\n{result.StdErr}";

            foreach (var line in ProcessRunner.SplitLines(output))
            {
                if (line.Trim().Length > 0)
                {
                    logCb($"  {line.Trim()}");
                }
            }

            return result.ExitCode == 0;
        }
        catch (Exception e)
        {
            logCb($"[ERROR] Failed to execute chdman verify: {e.Message}");
            return false;
        }
    }
}
