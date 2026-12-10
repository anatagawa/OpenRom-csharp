// OpenROM — Universal ROM Compression Suite
// C# port of the Dart core by M5 Dev | GPL v3

using System.Globalization;
using OpenRom.Core.Internal;

namespace OpenRom.Core;

public sealed class GdiTrack
{
    public required int Number { get; init; }
    public required int Lba { get; init; }

    /// <summary>4 = data, anything else = audio.</summary>
    public required int TrackType { get; init; }
    public required int SectorSize { get; init; }

    /// <summary>Absolute path of the track file.</summary>
    public required string FileName { get; init; }
    public required long FileSize { get; init; }

    public bool IsData => TrackType == 4;

    public Dictionary<string, object?> ToJson() => new()
    {
        ["number"] = Number,
        ["lba"] = Lba,
        ["type"] = IsData ? "Data" : "Audio",
        ["sector_size"] = SectorSize,
        ["filename"] = Path.GetFileName(FileName),
        ["filesize"] = FileSize,
    };
}

public static class GdiReader
{
    private static readonly char[] Whitespace = [' ', '\t'];

    public static List<GdiTrack> ParseGdi(string gdiPath)
    {
        if (!File.Exists(gdiPath))
        {
            throw new FileNotFoundException($"GDI file not found: {gdiPath}", gdiPath);
        }

        var gdiDir = PathUtil.DirName(gdiPath);
        var tracks = new List<GdiTrack>();

        // First non-empty line is the track count
        foreach (var line in File.ReadLines(gdiPath).Where(l => l.Trim().Length > 0).Skip(1))
        {
            var parts = line.Trim().Split(Whitespace, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 5) continue;

            if (!TryParseInt(parts[0], out var num) ||
                !TryParseInt(parts[1], out var lba) ||
                !TryParseInt(parts[2], out var trackType) ||
                !TryParseInt(parts[3], out var sectorSize))
            {
                continue;
            }

            var filename = parts[4];
            if (filename.Length >= 2 &&
                ((filename.StartsWith('"') && filename.EndsWith('"')) ||
                 (filename.StartsWith('\'') && filename.EndsWith('\''))))
            {
                filename = filename[1..^1];
            }

            try
            {
                var filepath = Path.Combine(gdiDir, filename);
                tracks.Add(new GdiTrack
                {
                    Number = num,
                    Lba = lba,
                    TrackType = trackType,
                    SectorSize = sectorSize,
                    FileName = filepath,
                    FileSize = File.Exists(filepath) ? new FileInfo(filepath).Length : 0,
                });
            }
            catch
            {
                // Unusable track line
            }
        }

        return tracks;
    }

    private static bool TryParseInt(string text, out int value) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

    public static byte[] ExtractIpBinFromGdi(string gdiPath)
    {
        var dataTracks = ParseGdi(gdiPath).Where(t => t.IsData).ToList();
        if (dataTracks.Count == 0)
        {
            throw new InvalidDataException("No data tracks found in GDI.");
        }

        // IP.BIN sits at the start of the high-density area
        var track = dataTracks.FirstOrDefault(t => t.Lba >= 45000) ?? dataTracks[0];
        if (!File.Exists(track.FileName))
        {
            throw new FileNotFoundException($"Track file not found: {track.FileName}", track.FileName);
        }

        using var fs = File.OpenRead(track.FileName);
        if (track.SectorSize == 2352)
        {
            var sector = new byte[2352];
            if (fs.ReadAtLeast(sector, sector.Length, throwOnEndOfStream: false) < sector.Length)
            {
                throw new InvalidDataException("Track file too small to read sector.");
            }
            return sector[16..(16 + 2048)];
        }

        var data = new byte[2048];
        if (fs.ReadAtLeast(data, data.Length, throwOnEndOfStream: false) < data.Length)
        {
            throw new InvalidDataException("Track file too small to read 2048 bytes.");
        }
        return data;
    }
}
