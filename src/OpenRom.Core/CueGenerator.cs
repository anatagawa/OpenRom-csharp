// OpenROM — Universal ROM Compression Suite
// C# port of the Dart core by M5 Dev | GPL v3

using OpenRom.Core.Internal;

namespace OpenRom.Core;

public static class CueGenerator
{
    private static ReadOnlySpan<byte> CdSync =>
        [0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00];

    public static string DetectBinMode(string binPath)
    {
        try
        {
            Span<byte> buffer = stackalloc byte[32];
            int read;
            using (var fs = File.OpenRead(binPath))
            {
                read = fs.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            }
            ReadOnlySpan<byte> header = buffer[..read];

            if (header.Length >= 16)
            {
                if (header[..12].SequenceEqual(CdSync))
                {
                    var modeByte = header[15];
                    if (modeByte == 1) return "MODE1/2352";
                    if (modeByte == 2) return "MODE2/2352";
                }
                if (header.Length >= 28 && header.Slice(16, 12).SequenceEqual(CdSync))
                {
                    return "MODE2/2352";
                }
            }
        }
        catch
        {
            // Fall through to the size heuristic
        }

        try
        {
            var size = new FileInfo(binPath).Length;
            if (size % 2352 == 0) return "MODE2/2352";
            if (size % 2048 == 0) return "MODE1/2048";
        }
        catch
        {
            // Unreadable file
        }

        return "MODE2/2352";
    }

    public static string GenerateCue(string binPath, string? outputDir = null)
    {
        if (!File.Exists(binPath))
        {
            throw new FileNotFoundException($"BIN file not found: {binPath}", binPath);
        }

        var targetDir = !string.IsNullOrEmpty(outputDir) ? outputDir : PathUtil.DirName(binPath);
        Directory.CreateDirectory(targetDir);

        var binName = Path.GetFileName(binPath);
        var cuePath = Path.Combine(targetDir, $"{PathUtil.StripLastExtension(binName)}.cue");

        File.WriteAllText(cuePath, BuildSingleTrackCue(binName, DetectBinMode(binPath)));
        return cuePath;
    }

    internal static string BuildSingleTrackCue(string binName, string trackMode) =>
        $"FILE \"{binName}\" BINARY\n  TRACK 01 {trackMode}\n    INDEX 01 00:00:00\n";
}
