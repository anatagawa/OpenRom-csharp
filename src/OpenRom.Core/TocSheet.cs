// OpenROM — Universal ROM Compression Suite | GPL v3

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace OpenRom.Core;

/// <summary>One track of a cdrdao TOC file.</summary>
/// <param name="Mode">AUDIO, MODE1, MODE1_RAW, MODE2, MODE2_RAW, MODE2_FORM1...</param>
/// <param name="File">Absolute path of the file holding the track, null when it has none.</param>
/// <param name="Offset">Where the track starts in that file, in bytes.</param>
/// <param name="Frames">Length of the part held in the file, when the TOC gives it.</param>
/// <param name="Swap">True when the audio samples are stored little-endian (SWAP keyword).</param>
public sealed record TocTrack(string Mode, string? File, long Offset, long? Frames = null, bool Swap = false)
{
    public bool IsAudio => Mode.Equals("AUDIO", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// cdrdao TOC files: a text description of a disc ("CD_ROM", then one TRACK block per track)
/// next to a BIN holding the data. chdman writes one whenever a CD is extracted to a name that
/// ends in neither .cue nor .gdi, so they are often found under a misleading ".iso" name.
/// </summary>
public static partial class TocSheet
{
    private const int MaxTocBytes = 1024 * 1024;
    private const int SectorSize = 2352;

    private static readonly string[] Headers = ["CD_ROM_XA", "CD_ROM", "CD_DA", "CD_I"];

    [GeneratedRegex(@"^\s*TRACK\s+(\S+)", RegexOptions.IgnoreCase)]
    private static partial Regex TrackRegex();

    [GeneratedRegex(@"^\s*(?:DATAFILE|AUDIOFILE|FILE)\s+""([^""]+)""(?:\s+SWAP)?(?:\s+#(\d+))?(?:\s+(\d+:\d+:\d+))?", RegexOptions.IgnoreCase)]
    private static partial Regex FileRegex();

    [GeneratedRegex(@"^\s*(ZERO|SILENCE|START)\b.*?(\d+:\d+:\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex GapRegex();

    /// <summary>True when the file is a TOC description, whatever its extension says.</summary>
    public static bool IsToc(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length == 0 || info.Length > MaxTocBytes) return false;

            using var reader = new StreamReader(path, Encoding.Latin1);
            for (var i = 0; i < 64 && reader.ReadLine() is { } line; i++)
            {
                line = line.Trim();
                if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal)) continue;
                // The first statement of a TOC is the disc type
                return Headers.Any(h => line.Equals(h, StringComparison.Ordinal));
            }
        }
        catch
        {
            // Unreadable file: not a TOC we can use
        }
        return false;
    }

    /// <summary>The TOC file of the same folder that lists <paramref name="binPath"/> among its tracks.</summary>
    public static string? FindFor(string binPath)
    {
        try
        {
            var full = Path.GetFullPath(binPath);
            var folder = Path.GetDirectoryName(full);
            if (folder == null) return null;

            foreach (var candidate in new DirectoryInfo(folder).EnumerateFiles().Where(f => f.Length <= MaxTocBytes).Take(500))
            {
                if (IsToc(candidate.FullName) &&
                    Parse(candidate.FullName).Any(t => string.Equals(t.File, full, StringComparison.OrdinalIgnoreCase)))
                {
                    return candidate.FullName;
                }
            }
        }
        catch
        {
            // Folder not readable
        }
        return null;
    }

    private sealed class Entry(string mode)
    {
        public string Mode = mode;
        public string? File;
        public long Offset;
        public long? Frames;
        public int FileLine = -1;
        public int FileNameEnd;
        public bool Swap;
        public long Zero;
        public long Start;
        /// <summary>Pregap frames that sit at the start of the track's file although the TOC says they do not.</summary>
        public long Hidden;
    }

    public static List<TocTrack> Parse(string path) =>
        Read(path, out _)
            .Select(t => new TocTrack(t.Mode, t.File, t.Offset + t.Hidden * SectorSize, t.Frames - t.Hidden, t.Swap))
            .ToList();

    /// <summary>
    /// chdman describes a pregap stored in the image as "ZERO ... START ..." while leaving its
    /// sectors in the track's file. Read back, the pregap is counted twice and the data track ends
    /// up later on the disc than its own sector addresses say: no emulator boots that.
    /// </summary>
    /// <returns>The TOC text with such tracks starting after their pregap, or null when the TOC is fine.</returns>
    public static string? Repair(string path)
    {
        try
        {
            var tracks = Read(path, out var lines);
            if (!tracks.Any(t => t.Hidden > 0)) return null;

            foreach (var t in tracks.Where(t => t.Hidden > 0))
            {
                var frames = t.Frames!.Value - t.Hidden;
                var length = string.Create(CultureInfo.InvariantCulture, $"{frames / 4500:00}:{frames / 75 % 60:00}:{frames % 75:00}");
                var offset = (t.Offset + t.Hidden * SectorSize).ToString(CultureInfo.InvariantCulture);
                lines[t.FileLine] = $"{lines[t.FileLine][..t.FileNameEnd]}{(t.Swap ? " SWAP" : "")} #{offset} {length}";
            }
            return string.Join("\r\n", lines) + "\r\n";
        }
        catch
        {
            return null;
        }
    }

    private static List<Entry> Read(string path, out string[] lines)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(path)) ?? string.Empty;
        var tracks = new List<Entry>();
        lines = File.ReadAllLines(path, Encoding.Latin1);
        Entry? current = null;

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (TrackRegex().Match(line) is { Success: true } track)
            {
                tracks.Add(current = new Entry(track.Groups[1].Value));
            }
            else if (current == null)
            {
                continue;
            }
            else if (current.File == null && FileRegex().Match(line) is { Success: true } file)
            {
                current.File = Path.Combine(folder, file.Groups[1].Value);
                current.Offset = file.Groups[2].Success ? long.Parse(file.Groups[2].Value, CultureInfo.InvariantCulture) : 0;
                current.Frames = file.Groups[3].Success ? MsfToFrames(file.Groups[3].Value) : null;
                current.FileLine = i;
                current.FileNameEnd = file.Groups[1].Index + file.Groups[1].Length + 1;
                current.Swap = line.Contains(" SWAP", StringComparison.OrdinalIgnoreCase);
            }
            else if (GapRegex().Match(line) is { Success: true } gap)
            {
                var frames = MsfToFrames(gap.Groups[2].Value);
                if (gap.Groups[1].Value.Equals("START", StringComparison.OrdinalIgnoreCase)) current.Start = frames;
                else if (current.File == null) current.Zero += frames;
            }
        }

        // Where each track begins on the disc, to compare with the address its sectors carry
        long? position = 0;
        foreach (var t in tracks)
        {
            if (position != null && t.File != null && t.Start > 0 && t.Zero >= t.Start && t.Frames > t.Start &&
                t.Mode.ToUpperInvariant() is "MODE1_RAW" or "MODE2_RAW" &&
                SectorAddress(t.File, t.Offset + t.Start * SectorSize) == position + t.Start)
            {
                t.Hidden = t.Start;
            }
            position = t.Frames == null ? null : position + t.Frames + (t.Hidden > 0 ? 0 : t.Zero);
        }
        return tracks;
    }

    private static long MsfToFrames(string msf)
    {
        var parts = msf.Split(':');
        return (long.Parse(parts[0], CultureInfo.InvariantCulture) * 60 + long.Parse(parts[1], CultureInfo.InvariantCulture)) * 75
               + long.Parse(parts[2], CultureInfo.InvariantCulture);
    }

    /// <summary>Address written in the header of a raw sector, in frames from the start of the disc.</summary>
    private static long? SectorAddress(string file, long offset)
    {
        try
        {
            using var fs = File.OpenRead(file);
            fs.Position = offset;
            Span<byte> head = stackalloc byte[15];
            if (fs.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) < head.Length) return null;
            if (head[0] != 0 || head[11] != 0 || head[1..11].IndexOfAnyExcept((byte)0xFF) >= 0) return null;

            static int Bcd(byte b) => (b >> 4) * 10 + (b & 15);
            return (Bcd(head[12]) * 60 + Bcd(head[13])) * 75 + Bcd(head[14]) - 150;
        }
        catch
        {
            return null;
        }
    }
}
