// OpenROM — Universal ROM Compression Suite
// C# port of the Dart core by M5 Dev | GPL v3

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using OpenRom.Core.Internal;

namespace OpenRom.Core;

public sealed record CueTrackIndex(int Number, string Msf);

public sealed class CueTrack
{
    public required int TrackNumber { get; init; }
    public required string Mode { get; init; }

    /// <summary>Absolute path of the BIN this track lives in, null when no FILE line preceded it.</summary>
    public required string? File { get; init; }
    public required string RelFile { get; init; }
    public List<CueTrackIndex> Indexes { get; } = [];
}

public sealed record BinMergeResult(string MergedBinPath, string MergedCuePath);

public static partial class BinMerger
{
    [GeneratedRegex("""FILE\s+["']?([^"']+)["']?\s+BINARY""", RegexOptions.IgnoreCase)]
    private static partial Regex FileRegex();

    [GeneratedRegex(@"TRACK\s+(\d+)\s+([^\s]+)", RegexOptions.IgnoreCase)]
    private static partial Regex TrackRegex();

    [GeneratedRegex(@"INDEX\s+(\d+)\s+(\d{2}:\d{2}:\d{2})", RegexOptions.IgnoreCase)]
    private static partial Regex IndexRegex();

    private static string SectorsToMsf(int sectors)
    {
        var mm = sectors / (75 * 60);
        var rem = sectors % (75 * 60);
        return $"{mm:D2}:{rem / 75:D2}:{rem % 75:D2}";
    }

    private static int MsfToSectors(string msf)
    {
        var parts = msf.Split(':').Select(s => int.Parse(s, CultureInfo.InvariantCulture)).ToArray();
        return parts[0] * 60 * 75 + parts[1] * 75 + parts[2];
    }

    private static int GetSectorSize(string mode)
    {
        if (mode.Contains("2048")) return 2048;
        if (mode.Contains("2336")) return 2336;
        return 2352;
    }

    public static List<CueTrack> ParseCue(string cuePath)
    {
        var cueDir = PathUtil.DirName(cuePath);
        var tracks = new List<CueTrack>();
        string? currentFile = null;

        foreach (var line in File.ReadLines(cuePath))
        {
            var lineStr = line.Trim();

            var fm = FileRegex().Match(lineStr);
            if (fm.Success)
            {
                currentFile = Path.Combine(cueDir, fm.Groups[1].Value);
                continue;
            }

            var tm = TrackRegex().Match(lineStr);
            if (tm.Success)
            {
                tracks.Add(new CueTrack
                {
                    TrackNumber = int.Parse(tm.Groups[1].Value, CultureInfo.InvariantCulture),
                    Mode = tm.Groups[2].Value,
                    File = currentFile,
                    RelFile = currentFile != null ? Path.GetFileName(currentFile) : string.Empty,
                });
                continue;
            }

            var im = IndexRegex().Match(lineStr);
            if (im.Success && tracks.Count > 0)
            {
                tracks[^1].Indexes.Add(new CueTrackIndex(
                    int.Parse(im.Groups[1].Value, CultureInfo.InvariantCulture),
                    im.Groups[2].Value));
            }
        }

        return tracks;
    }

    public static BinMergeResult MergeBins(string cuePath, string? outputDir = null, Action<double>? onProgress = null)
    {
        if (!File.Exists(cuePath))
        {
            throw new FileNotFoundException($"CUE file not found: {cuePath}", cuePath);
        }

        var targetDir = !string.IsNullOrEmpty(outputDir) ? outputDir : PathUtil.DirName(cuePath);
        Directory.CreateDirectory(targetDir);

        var tracks = ParseCue(cuePath);
        if (tracks.Count == 0)
        {
            throw new InvalidDataException($"No tracks found in CUE file: {cuePath}");
        }

        foreach (var t in tracks)
        {
            if (t.File == null || !File.Exists(t.File))
            {
                throw new FileNotFoundException($"Referenced BIN file not found: {t.File}", t.File);
            }
        }

        var baseStem = PathUtil.StripLastExtension(Path.GetFileName(cuePath));
        var mergedBinName = $"{baseStem}_merged.bin";
        var mergedBinPath = Path.Combine(targetDir, mergedBinName);
        var mergedCuePath = Path.Combine(targetDir, $"{baseStem}_merged.cue");

        var totalBytes = tracks.Sum(t => new FileInfo(t.File!).Length);
        long bytesWritten = 0;
        var accumulatedSectors = 0;

        var cue = new StringBuilder();
        cue.Append($"FILE \"{mergedBinName}\" BINARY\n");

        using (var outStream = File.Create(mergedBinPath))
        {
            var buffer = new byte[1024 * 1024];
            foreach (var t in tracks)
            {
                var binPath = t.File!;
                var sectorsInFile = (int)(new FileInfo(binPath).Length / GetSectorSize(t.Mode));

                // Index times are relative to the start of their own file, so they move by
                // the size of everything merged before it. (The Dart original also subtracts
                // the track's INDEX 01 time, which misplaces every track whose file starts
                // with a pregap, e.g. "INDEX 00 00:00:00 / INDEX 01 00:02:00".)
                List<CueTrackIndex> computedIndexes = t.Indexes.Count > 0
                    ? t.Indexes
                        .Select(i => i with { Msf = SectorsToMsf(accumulatedSectors + MsfToSectors(i.Msf)) })
                        .ToList()
                    : [new CueTrackIndex(1, SectorsToMsf(accumulatedSectors))];

                cue.Append($"  TRACK {t.TrackNumber:D2} {t.Mode}\n");
                foreach (var idx in computedIndexes)
                {
                    cue.Append($"    INDEX {idx.Number:D2} {idx.Msf}\n");
                }

                accumulatedSectors += sectorsInFile;

                using var inStream = File.OpenRead(binPath);
                int read;
                while ((read = inStream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    outStream.Write(buffer, 0, read);
                    bytesWritten += read;
                    if (onProgress != null && totalBytes > 0)
                    {
                        onProgress(Math.Clamp(bytesWritten / (double)totalBytes * 100.0, 0.0, 100.0));
                    }
                }
            }
        }

        onProgress?.Invoke(100.0);

        File.WriteAllText(mergedCuePath, cue.ToString());
        return new BinMergeResult(mergedBinPath, mergedCuePath);
    }
}
