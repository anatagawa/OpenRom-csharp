// OpenROM — Universal ROM Compression Suite
// C# port of the Dart core by M5 Dev | GPL v3

using System.Buffers.Binary;
using System.Globalization;
using System.Text.RegularExpressions;
using OpenRom.Core.Internal;

namespace OpenRom.Core;

/// <summary>
/// Tells which system a CHD was made for. A CHD is compressed, so its content cannot be read
/// directly: chdman extracts the first megabytes of each data track into a temporary file, and
/// the usual disc signatures are looked up there.
/// </summary>
public static partial class ChdInspector
{
    private const int FrameSize = 2448; // 2352-byte sector + 96 bytes of subcode
    private const int SectorSize = 2352;
    private const int SampleBytes = 3 * 1024 * 1024;
    private const int MaxDataTracks = 4;

    [GeneratedRegex(@"TRACK:(\d+)\s+TYPE:(\S+).*?FRAMES:(\d+)")]
    private static partial Regex TrackRegex();

    /// <returns>The platform name used by <see cref="Detector"/>, or null when it is not recognised
    /// or chdman is not available.</returns>
    public static string? GuessPlatform(string chdPath)
    {
        string? workDir = null;
        try
        {
            var chdman = Detector.GetChdmanPath();
            if (Path.IsPathFullyQualified(chdman) && !File.Exists(chdman)) return null;

            int version;
            int hunkBytes;
            int unitBytes;
            using (var fs = File.OpenRead(chdPath))
            {
                Span<byte> header = stackalloc byte[64];
                if (fs.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) < header.Length) return null;
                version = BinaryPrimitives.ReadInt32BigEndian(header[12..]);
                hunkBytes = BinaryPrimitives.ReadInt32BigEndian(header[56..]);
                unitBytes = BinaryPrimitives.ReadInt32BigEndian(header[60..]);
            }
            if (version != 5 || hunkBytes <= 0) return null;

            workDir = Directory.CreateTempSubdirectory("openrom_chd_").FullName;
            var hunkCount = Math.Max(1, SampleBytes / hunkBytes);

            // DVD image: plain 2048-byte sectors from the start
            if (unitBytes != FrameSize)
            {
                var sample = Path.Combine(workDir, "dvd.iso");
                return ExtractRaw(chdman, chdPath, sample, 0, hunkCount)
                    ? Known(Detector.GuessPlatformOfTracks("ISO", [(sample, 0)]))
                    : null;
            }

            // CD image: find where each data track starts, in frames
            var info = ProcessRunner.Run(chdman, ["info", "-i", chdPath]);
            if (info.ExitCode != 0) return null;
            if (info.StdOut.Contains("Tag='CHGD'", StringComparison.Ordinal)) return "Dreamcast";

            var framesPerHunk = hunkBytes / FrameSize;
            var samples = new List<(string File, long Offset)>();
            long trackStart = 0;

            foreach (Match track in TrackRegex().Matches(info.StdOut))
            {
                var frames = long.Parse(track.Groups[3].Value, CultureInfo.InvariantCulture);
                if (track.Groups[2].Value != "AUDIO" && samples.Count < MaxDataTracks)
                {
                    var raw = Path.Combine(workDir, $"track{track.Groups[1].Value}.raw");
                    if (ExtractRaw(chdman, chdPath, raw, trackStart / framesPerHunk, hunkCount))
                    {
                        var sectors = Path.ChangeExtension(raw, ".bin");
                        StripSubcode(raw, sectors, skipFrames: (int)(trackStart % framesPerHunk));
                        samples.Add((sectors, 0));
                    }
                }
                // Tracks are padded to a multiple of 4 frames inside the CHD
                trackStart += (frames + 3) / 4 * 4;
            }

            if (samples.Count == 0)
            {
                // Audio tracks only: a CD-i Ready disc keeps its data at the start of track 1
                var raw = Path.Combine(workDir, "start.raw");
                if (!ExtractRaw(chdman, chdPath, raw, 0, hunkCount)) return null;
                var sectors = Path.ChangeExtension(raw, ".bin");
                StripSubcode(raw, sectors, skipFrames: 0);
                samples.Add((sectors, 0));
            }

            return Known(Detector.GuessPlatformOfTracks("BIN", samples));
        }
        catch
        {
            return null;
        }
        finally
        {
            try
            {
                if (workDir != null) Directory.Delete(workDir, recursive: true);
            }
            catch
            {
                // Leftover temporary folder
            }
        }
    }

    private static string? Known(string platform) => platform == "UNKNOWN" ? null : platform;

    private static bool ExtractRaw(string chdman, string chdPath, string output, long firstHunk, int hunkCount)
    {
        List<string> args =
        [
            "extractraw", "-f", "-i", chdPath, "-o", output,
            "-ish", firstHunk.ToString(CultureInfo.InvariantCulture),
            "-ih", hunkCount.ToString(CultureInfo.InvariantCulture),
        ];
        if (ProcessRunner.Run(chdman, args).ExitCode == 0 && File.Exists(output)) return true;

        // Fewer hunks left than asked for: take everything from that point
        args.RemoveRange(args.Count - 2, 2);
        return ProcessRunner.Run(chdman, args).ExitCode == 0 && File.Exists(output);
    }

    /// <summary>Turns 2448-byte CHD frames into the 2352-byte sectors of a BIN file.</summary>
    private static void StripSubcode(string rawPath, string binPath, int skipFrames)
    {
        using var input = File.OpenRead(rawPath);
        using var output = File.Create(binPath);
        input.Position = (long)skipFrames * FrameSize;

        var frame = new byte[FrameSize];
        while (output.Length < SampleBytes &&
               input.ReadAtLeast(frame, FrameSize, throwOnEndOfStream: false) == FrameSize)
        {
            output.Write(frame, 0, SectorSize);
        }
    }
}
