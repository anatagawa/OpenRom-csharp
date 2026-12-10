// OpenROM — Universal ROM Compression Suite
// C# port of the Dart core by M5 Dev | GPL v3

using System.Buffers.Binary;
using System.Globalization;
using OpenRom.Core.Internal;

namespace OpenRom.Core;

public sealed class DetectionResult
{
    /// <summary>Set when the file could not be inspected; every other member is then meaningless.</summary>
    public string? Error { get; init; }

    public string Format { get; init; } = "UNKNOWN";
    public string Platform { get; set; } = "UNKNOWN";
    public long SizeBytes { get; init; }
    public string SizeStr { get; init; } = string.Empty;
    public bool NeedsEcmDecode { get; init; }
    public string? PairedCue { get; set; }
    public string? PairedBin { get; set; }

    /// <summary>"cd", "gd" (Dreamcast GD-ROM) or "dvd" for CHD files, null otherwise.</summary>
    public string? ChdType { get; init; }

    public IReadOnlyList<string> ValidTargets { get; init; } = [];
    public string BadgeColor { get; init; } = string.Empty;
    public string? FilePath { get; set; }
    public string? FileName { get; set; }

    public bool HasError => Error != null;

    /// <summary>Same keys as the JSON emitted by the original CLI.</summary>
    public Dictionary<string, object?> ToJson()
    {
        var json = new Dictionary<string, object?>();
        if (HasError)
        {
            json["error"] = Error;
        }
        else
        {
            json["format"] = Format;
            json["platform"] = Platform;
            json["size_bytes"] = SizeBytes;
            json["size_str"] = SizeStr;
            json["needs_ecm_decode"] = NeedsEcmDecode;
            json["paired_cue"] = PairedCue;
            json["paired_bin"] = PairedBin;
            json["chd_type"] = ChdType;
            json["valid_targets"] = ValidTargets;
            json["badge_color"] = BadgeColor;
        }
        if (FilePath != null) json["filepath"] = FilePath;
        if (FileName != null) json["filename"] = FileName;
        return json;
    }
}

public static class Detector
{
    public static readonly IReadOnlyDictionary<string, string> SupportedInput = new Dictionary<string, string>
    {
        [".iso"] = "ISO",
        [".bin"] = "BIN",
        [".cue"] = "CUE",
        [".gdi"] = "GDI",
        [".cdi"] = "CDI",
        [".img"] = "IMG",
        [".ecm"] = "ECM",
        [".chd"] = "CHD",
        [".cso"] = "CSO",
        [".zso"] = "ZSO",
        [".rvz"] = "RVZ",
        [".wia"] = "WIA",
        [".wbfs"] = "WBFS",
        [".wud"] = "WUD",
        [".wux"] = "WUX",
        [".wua"] = "WUA",
        [".nkit.iso"] = "NKIT",
        [".gcz"] = "GCZ",
        [".cci"] = "CCI",
        [".zar"] = "ZAR",
        [".toc"] = "TOC",
    };

    public static readonly IReadOnlyDictionary<string, string> PlatformMap = new Dictionary<string, string>
    {
        ["ISO"] = "ISO Image",
        ["BIN"] = "CD Image",
        ["CUE"] = "CD Cue Sheet",
        ["TOC"] = "CD TOC Sheet",
        ["GDI"] = "Dreamcast GDI",
        ["CDI"] = "Dreamcast CDI",
        ["IMG"] = "Disk Image",
        ["ECM"] = "ECM Compressed",
        ["CHD"] = "CHD Archive",
        ["CSO"] = "Compressed ISO",
        ["ZSO"] = "Compressed ISO",
        ["XISO"] = "Xbox ISO",
        ["CCI"] = "Xbox 360 CCI",
        ["ZAR"] = "Xbox 360 ZAR",
        ["RVZ"] = "GameCube / Wii",
        ["WIA"] = "GameCube / Wii",
        ["WBFS"] = "Wii",
        ["GCZ"] = "GameCube / Wii",
        ["WUD"] = "Wii U",
        ["WUX"] = "Wii U",
        ["WUA"] = "Wii U (ZArchive)",
        ["NKIT"] = "GameCube / Wii",
        ["Saturn"] = "Sega Saturn",
        ["Sega CD"] = "Sega CD / Mega-CD",
        ["PC-Engine CD"] = "PC-Engine CD / TurboGrafx-CD",
        ["Neo Geo CD"] = "Neo Geo CD",
    };

    public static readonly IReadOnlyDictionary<string, string> FormatColors = new Dictionary<string, string>
    {
        ["ISO"] = "#e94560",
        ["BIN"] = "#f9a825",
        ["CUE"] = "#f9a825",
        ["TOC"] = "#f9a825",
        ["GDI"] = "#9c27b0",
        ["CDI"] = "#7b1fa2",
        ["IMG"] = "#673ab7",
        ["CHD"] = "#00bcd4",
        ["CSO"] = "#4caf50",
        ["ZSO"] = "#4caf50",
        ["ECM"] = "#ff9800",
        ["XISO"] = "#e91e63",
        ["CCI"] = "#4caf50",
        ["ZAR"] = "#388e3c",
        ["RVZ"] = "#3f51b5",
        ["WIA"] = "#5c6bc0",
        ["WBFS"] = "#7986cb",
        ["GCZ"] = "#9fa8da",
        ["WUD"] = "#e65100",
        ["WUX"] = "#ef6c00",
        ["WUA"] = "#e65100",
        ["NKIT"] = "#1a237e",
        ["UNKNOWN"] = "#7a8a9a",
        ["Saturn"] = "#1565c0",
        ["Sega CD"] = "#4a148c",
        ["PC-Engine CD"] = "#bf360c",
        ["Neo Geo CD"] = "#b71c1c",
    };

    /// <summary>Source format -> allowed targets, in display order.</summary>
    public static readonly IReadOnlyList<KeyValuePair<string, IReadOnlyList<string>>> ConversionList =
    [
        new("ISO", ["CHD", "CSO", "ECM", "XISO", "RVZ", "NKIT"]),
        new("BIN", ["CHD", "ECM"]),
        new("CUE", ["CHD"]),
        new("TOC", ["CHD"]),
        new("GDI", ["CHD"]),
        new("CDI", ["CHD"]),
        new("IMG", ["CHD"]),
        new("CHD", ["ISO", "BIN/CUE", "GDI"]),
        new("CSO", ["ISO"]),
        new("ZSO", ["ISO"]),
        new("ECM", ["ISO", "BIN"]),
        new("XISO", ["Files"]),
        new("RVZ", ["ISO"]),
        new("WIA", ["ISO"]),
        new("WBFS", ["ISO"]),
        new("GCZ", ["ISO"]),
        new("WUD", ["ISO", "WUA"]),
        new("WUX", ["ISO", "WUA"]),
        new("NKIT", ["ISO"]),
        new("WUA", ["ISO", "WUD"]),
        new("CCI", ["ISO"]),
        new("ZAR", ["ISO"]),
    ];

    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> ConversionMap =
        ConversionList.ToDictionary(kv => kv.Key, kv => kv.Value);

    public static readonly IReadOnlyDictionary<string, string> CommandTemplates = new Dictionary<string, string>
    {
        ["ISO->CHD"] = "chdman createdvd -i \"{in}\" -o \"{out}\"",
        ["ISO->CSO"] = "maxcso \"{in}\" -o \"{out}\"",
        ["ISO->ECM"] = "ecm \"{in}\" \"{out}\"",
        ["ISO->XISO"] = "extract-xiso -r \"{in}\"",
        ["ISO->RVZ"] = "nodtool convert \"{in}\" \"{out}\"",
        ["BIN->CHD"] = "chdman createcd -i \"{cue}\" -o \"{out}\"",
        ["BIN->ECM"] = "ecm \"{in}\" \"{out}\"",
        ["CUE->CHD"] = "chdman createcd -i \"{in}\" -o \"{out}\"",
        ["GDI->CHD"] = "chdman createcd -i \"{in}\" -o \"{out}\"",
        ["CDI->CHD"] = "chdman createcd -i \"{in}\" -o \"{out}\"",
        ["IMG->CHD"] = "chdman createdvd -i \"{in}\" -o \"{out}\"",
        ["CHD->ISO"] = "chdman extractdvd -i \"{in}\" -o \"{out}\"",
        ["CHD->BIN/CUE"] = "chdman extractcd -i \"{in}\" -o \"{out_cue}\"",
        ["CHD->BIN"] = "chdman extractcd -i \"{in}\" -o \"{out_cue}\"",
        ["CSO->ISO"] = "maxcso --decompress \"{in}\" -o \"{out}\"",
        ["ZSO->ISO"] = "maxcso --decompress \"{in}\" -o \"{out}\"",
        ["ECM->ISO"] = "unecm \"{in}\" \"{out}\"",
        ["ECM->BIN"] = "unecm \"{in}\" \"{out}\"",
        ["XISO->Files"] = "extract-xiso -x \"{in}\" -d \"{out}\"",
        ["RVZ->ISO"] = "nodtool convert \"{in}\" \"{out}\"",
        ["WIA->ISO"] = "nodtool convert \"{in}\" \"{out}\"",
        ["WBFS->ISO"] = "nodtool convert \"{in}\" \"{out}\"",
        ["GCZ->ISO"] = "nodtool convert \"{in}\" \"{out}\"",
        ["WUD->ISO"] = "nkit convert -i \"{in}\" -o \"{out}\"",
        ["WUX->ISO"] = "nkit convert -i \"{in}\" -o \"{out}\"",
        ["WUD->WUA"] = "nkit convert -i \"{in}\" -o \"{out}\"",
        ["WUX->WUA"] = "nkit convert -i \"{in}\" -o \"{out}\"",
        ["WUA->ISO"] = "nkit convert -i \"{in}\" -o \"{out}\"",
        ["WUA->WUD"] = "nkit convert -i \"{in}\" -o \"{out}\"",
        ["NKIT->ISO"] = "nkit convert -i \"{in}\" -o \"{out}\"",
        ["ISO->NKIT"] = "nkit convert -i \"{in}\" -o \"{out}\"",
        ["CCI->ISO"] = "xgdtool --xiso \"{in}\" \"{outdir}\"",
        ["ZAR->ISO"] = "xgdtool --xiso \"{in}\" \"{outdir}\"",
    };

    // Magic bytes
    private static ReadOnlySpan<byte> ChdMagic => "MComprHD"u8;
    private static ReadOnlySpan<byte> Ps2Magic => "PLAYSTATION"u8;
    private static ReadOnlySpan<byte> Ps1Magic => "PlayStation"u8;
    private const uint GcMagic = 0xC2339F3D;
    private const uint WiiMagic = 0x5D1C9EA3;

    // Opera file system volume header: record type 1, five sync bytes, structure version 1
    private static ReadOnlySpan<byte> ThreeDoMagic => [0x01, 0x5A, 0x5A, 0x5A, 0x5A, 0x5A, 0x01];
    private static ReadOnlySpan<byte> SectorSync => [0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00];
    private static ReadOnlySpan<byte> CdiMagic => "CD-I "u8;
    private static ReadOnlySpan<byte> PcFxMagic => "PC-FX:Hu_CD-ROM"u8;
    private static ReadOnlySpan<byte> DreamcastMagic => "SEGA SEGAKATANA"u8;
    private static ReadOnlySpan<byte> SaturnMagic1 => "SEGA SEGASATURN"u8;
    private static ReadOnlySpan<byte> SaturnMagic2 => "SEGA SATURN "u8;
    private static ReadOnlySpan<byte> SegaCdMagic1 => "SEGADISCSYSTEM"u8;
    private static ReadOnlySpan<byte> SegaCdMagic2 => "SEGA_CD"u8;
    private static ReadOnlySpan<byte> PceCdMagic => "PC Engine CD-ROM SYSTEM"u8;
    private static ReadOnlySpan<byte> NeoGeoCdMagic => "NEO-GEO CD"u8;

    private static ReadOnlySpan<byte> XboxMagic => "MICROSOFT*XBOX*MEDIA"u8;
    private const int XboxOffset1 = 0x10000;
    private const int XboxOffset2 = 0x2090000;

    public static string GetExtension(string filename)
    {
        var nameLower = filename.ToLowerInvariant();
        if (nameLower.EndsWith(".nkit.iso", StringComparison.Ordinal))
        {
            return "nkit.iso";
        }
        var parts = nameLower.Split('.');
        return parts.Length > 1 ? parts[^1] : string.Empty;
    }

    public static string GetOutputName(string inputFile, string newExt)
    {
        var cleanExt = newExt.StartsWith('.') ? newExt[1..] : newExt;
        var baseName = inputFile.EndsWith(".nkit.iso", StringComparison.OrdinalIgnoreCase)
            ? inputFile[..^9]
            : PathUtil.StripLastExtension(inputFile);
        if (baseName.EndsWith($".{cleanExt}", StringComparison.OrdinalIgnoreCase))
        {
            return baseName;
        }
        return $"{baseName}.{cleanExt}";
    }

    public static string GetBadgeColor(string fmt) =>
        FormatColors.TryGetValue(fmt.ToUpperInvariant(), out var color) ? color : FormatColors["UNKNOWN"];

    public static IReadOnlyList<string> GetValidTargets(string fmt) =>
        ConversionMap.TryGetValue(fmt.ToUpperInvariant(), out var targets) ? targets : [];

    public static string GetCommandPreview(string fmt, string target, string filename = "game.iso")
    {
        var key = $"{fmt.ToUpperInvariant()}->{target.ToUpperInvariant()}";
        if (!CommandTemplates.TryGetValue(key, out var template))
        {
            return $"{fmt} -> {target}";
        }
        var outName = GetOutputName(filename, target.ToLowerInvariant().Replace("/cue", string.Empty));
        var cueName = $"{PathUtil.StripLastExtension(filename)}.cue";

        return template
            .Replace("{in}", filename)
            .Replace("{out}", outName)
            .Replace("{cue}", cueName)
            .Replace("{out_cue}", cueName);
    }

    public static DetectionResult DetectFile(string filepath)
    {
        if (!File.Exists(filepath))
        {
            return new DetectionResult { Error = $"File not found: {filepath}" };
        }

        var nameLower = Path.GetFileName(filepath).ToLowerInvariant();
        var ext = nameLower.EndsWith(".nkit.iso", StringComparison.Ordinal)
            ? ".nkit.iso"
            : Path.GetExtension(nameLower);

        var size = new FileInfo(filepath).Length;
        var fmt = SupportedInput.TryGetValue(ext, out var known) ? known : "UNKNOWN";
        // chdman names its cdrdao TOC after whatever output was asked for, ".iso" included:
        // go by the content, a real disc image is never a small text file
        if (fmt != "TOC" && TocSheet.IsToc(filepath)) fmt = "TOC";

        if (fmt == "CUE") size = CueImageSize(filepath) ?? size;
        if (fmt == "TOC") size = TocImageSize(filepath) ?? size;

        var dataTracks = LocateDataTracks(filepath, fmt);
        var (dataFile, dataOffset) = dataTracks[0];
        var header = ReadHeader(dataFile, 0x210000, dataOffset);

        var result = new DetectionResult
        {
            Format = fmt,
            Platform = GuessPlatform(filepath, fmt, size, header, dataTracks),
            SizeBytes = size,
            SizeStr = HumanSize(size),
            NeedsEcmDecode = fmt == "ECM",
            ChdType = fmt == "CHD" ? ReadChdType(filepath) : null,
            ValidTargets = GetValidTargets(fmt),
            BadgeColor = GetBadgeColor(fmt),
        };

        if (fmt == "BIN")
        {
            result.PairedCue = FindPair(filepath, ".cue");
        }
        else if (fmt == "CUE")
        {
            result.PairedBin = FindPair(filepath, ".bin");
        }

        return result;
    }

    public static List<DetectionResult> DetectFolder(string folderPath)
    {
        var results = new List<DetectionResult>();
        if (!Directory.Exists(folderPath)) return results;

        foreach (var path in Directory.EnumerateFiles(folderPath))
        {
            var fname = Path.GetFileName(path);
            if (SupportedInput.ContainsKey($".{GetExtension(fname)}"))
            {
                var info = DetectFile(path);
                info.FilePath = path;
                info.FileName = fname;
                results.Add(info);
            }
        }
        return results;
    }

    public static string GetChdmanPath() => AppConfig.GetToolPath("chdman");

    /// <summary>Platform of a disc whose data tracks are given as (file, offset) pairs.</summary>
    /// <param name="fmt">"ISO" for 2048-byte sector images, "BIN" for raw 2352-byte ones.</param>
    internal static string GuessPlatformOfTracks(string fmt, List<(string File, long Offset)> dataTracks)
    {
        var (file, offset) = dataTracks[0];
        return GuessPlatform(file, fmt, new FileInfo(file).Length, ReadHeader(file, 0x210000, offset), dataTracks);
    }

    private static byte[] ReadHeader(string filepath, int size, long offset = 0)
    {
        try
        {
            using var fs = File.OpenRead(filepath);
            if (offset >= fs.Length) return [];
            fs.Position = offset;
            var buffer = new byte[(int)Math.Min(size, fs.Length - offset)];
            var read = fs.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            return read == buffer.Length ? buffer : buffer[..read];
        }
        catch
        {
            return [];
        }
    }

    private static string GuessPlatform(string filepath, string fmt, long size, ReadOnlySpan<byte> header,
        List<(string File, long Offset)> dataTracks)
    {
        if (fmt == "CCI") return "Xbox 360";
        if (fmt == "ZAR") return "Xbox 360";
        if (fmt == "GDI") return "Dreamcast";
        if (fmt == "CDI") return "Dreamcast";
        if (fmt is "CSO" or "ZSO")
        {
            return size < 2L * 1024 * 1024 * 1024 ? "PSP" : "PSP / PS2";
        }
        if (fmt == "XISO") return "Xbox";

        // Data read as if it were audio (the hidden area of a CD-i Ready disc) is still
        // scrambled: put it back in the clear before looking for signatures
        if (fmt is "BIN" or "CUE" or "TOC" && DescrambleSectors(header) is { } clear) header = clear;

        if (fmt is "ISO" or "BIN" or "IMG" or "CUE" or "TOC")
        {
            if (fmt is "ISO" or "IMG")
            {
                if (HeaderHasXboxMagic(header) || FileHasXboxMagicSlow(filepath)) return "Xbox";
                if (HeaderHasPspMagic(header)) return "PSP";
                if (HeaderHasGcMagic(header)) return "GameCube";
                if (HeaderHasWiiMagic(header)) return "Wii";
            }

            if (HeaderHas3doMagic(header)) return "3DO";
            if (HeaderHasCdiMagic(header)) return "CD-i";
            if (AnyTrackHasPcFxMagic(dataTracks)) return "PC-FX";
            if (HeaderHasDreamcastMagic(header)) return "Dreamcast";
            if (HeaderHasSaturnMagic(header)) return "Saturn";
            if (HeaderHasSegaCdMagic(header)) return "Sega CD";
            if (HeaderHasPceCdMagic(header)) return "PC-Engine CD";
            if (HeaderHasNeoGeoCdMagic(header)) return "Neo Geo CD";
            if (ProbePlayStation(dataTracks[0].File, dataTracks[0].Offset) is { } playStation) return playStation;
            if (HeaderHasPs2Magic(header)) return "PS2";
            if (HeaderHasPs1Magic(header)) return "PS1";

            return "UNKNOWN";
        }

        return PlatformMap.TryGetValue(fmt, out var platform) ? platform : "ROM File";
    }

    private static readonly byte[] ScrambleTable = BuildScrambleTable();

    // ECMA-130 Annex B: 15-bit register, x^15 + x + 1, preset to 1, applied to bytes 12..2351
    private static byte[] BuildScrambleTable()
    {
        var table = new byte[2352 - 12];
        var register = 1;
        for (var i = 0; i < table.Length; i++)
        {
            var value = 0;
            for (var bit = 0; bit < 8; bit++)
            {
                value |= (register & 1) << bit;
                var feedback = (register ^ (register >> 1)) & 1;
                register = (register >> 1) | (feedback << 14);
            }
            table[i] = (byte)value;
        }
        return table;
    }

    /// <summary>
    /// Returns the sectors in the clear when <paramref name="header"/> holds raw data sectors as
    /// an audio rip captured them: scrambled, and possibly with each pair of bytes swapped.
    /// Null when the content is not in that state.
    /// </summary>
    private static byte[]? DescrambleSectors(ReadOnlySpan<byte> header)
    {
        ReadOnlySpan<byte> swappedSync = [0xFF, 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00, 0xFF];
        if (header.Length < 2352) return null;

        var swapped = header[..12].SequenceEqual(swappedSync);
        if (!swapped && !header[..12].SequenceEqual(SectorSync)) return null;

        var clear = header[..(header.Length / 2352 * 2352)].ToArray();
        if (swapped)
        {
            for (var i = 0; i + 1 < clear.Length; i += 2) (clear[i], clear[i + 1]) = (clear[i + 1], clear[i]);
        }

        // A sector already in the clear carries its mode (0, 1 or 2) right after the address
        if (clear[15] <= 2) return swapped ? clear : null;

        for (var sector = 0; sector < clear.Length; sector += 2352)
        {
            if (!clear.AsSpan(sector, 12).SequenceEqual(SectorSync)) break;
            for (var i = 12; i < 2352; i++) clear[sector + i] ^= ScrambleTable[i - 12];
        }
        return clear[15] <= 2 ? clear : null;
    }

    private static bool SublistEquals(ReadOnlySpan<byte> list, int offset, ReadOnlySpan<byte> sublist)
    {
        if (offset < 0 || offset + sublist.Length > list.Length) return false;
        return list.Slice(offset, sublist.Length).SequenceEqual(sublist);
    }

    private static ReadOnlySpan<byte> Head(ReadOnlySpan<byte> header, int max) =>
        header[..Math.Min(header.Length, max)];

    private static bool HeaderHasXboxMagic(ReadOnlySpan<byte> header) =>
        SublistEquals(header, XboxOffset1, XboxMagic);

    private static bool FileHasXboxMagicSlow(string filepath)
    {
        try
        {
            using var fs = File.OpenRead(filepath);
            if (fs.Length < XboxOffset2 + XboxMagic.Length) return false;
            fs.Position = XboxOffset2;
            Span<byte> bytes = stackalloc byte[XboxMagic.Length];
            fs.ReadExactly(bytes);
            return bytes.SequenceEqual(XboxMagic);
        }
        catch
        {
            return false;
        }
    }

    private static bool HeaderHasPspMagic(ReadOnlySpan<byte> header)
    {
        var slice = Head(header, 65536);
        return slice.IndexOf("PSP_GAME"u8) >= 0 || slice.IndexOf("UMD_DATA"u8) >= 0;
    }

    private static bool HeaderHasGcMagic(ReadOnlySpan<byte> header) =>
        header.Length >= 0x20 && BinaryPrimitives.ReadUInt32BigEndian(header[0x1C..]) == GcMagic;

    private static bool HeaderHasWiiMagic(ReadOnlySpan<byte> header) =>
        header.Length >= 0x1C && BinaryPrimitives.ReadUInt32BigEndian(header[0x18..]) == WiiMagic;

    private static bool HeaderHasPs2Magic(ReadOnlySpan<byte> header) =>
        header.Length >= 0x8800 && header[0x8000..0x8800].IndexOf(Ps2Magic) >= 0;

    private static bool HeaderHasPs1Magic(ReadOnlySpan<byte> header) =>
        Head(header, 65536).IndexOf(Ps1Magic) >= 0;

    // First sector of the disc, cooked or raw Mode 1
    private static bool HeaderHas3doMagic(ReadOnlySpan<byte> header) =>
        SublistEquals(header, 0x00, ThreeDoMagic) || SublistEquals(header, 0x10, ThreeDoMagic);

    // Disc label in sector 16, where ISO9660 has "CD001": cooked sectors, raw Mode 2
    // (24-byte header, the normal case for CD-i) or raw Mode 1 (16-byte header)
    private static bool HeaderHasCdiMagic(ReadOnlySpan<byte> header) =>
        SublistEquals(header, 16 * 2048 + 1, CdiMagic) ||
        SublistEquals(header, 16 * 2352 + 24 + 1, CdiMagic) ||
        SublistEquals(header, 16 * 2352 + 16 + 1, CdiMagic);

    // IP.BIN hardware id, at the start of the data area (2048-byte sectors) or after the
    // 16-byte sync + header of a raw 2352-byte sector
    private static bool HeaderHasDreamcastMagic(ReadOnlySpan<byte> header) =>
        SublistEquals(header, 0x10, DreamcastMagic) || SublistEquals(header, 0x00, DreamcastMagic);

    private static bool HeaderHasSaturnMagic(ReadOnlySpan<byte> header) =>
        SublistEquals(header, 0x10, SaturnMagic1) || SublistEquals(header, 0x00, SaturnMagic2);

    private static bool HeaderHasSegaCdMagic(ReadOnlySpan<byte> header) =>
        SublistEquals(header, 0x10, SegaCdMagic1) || SublistEquals(header, 0x00, SegaCdMagic2);

    // The boot block is the second sector of the data track: at 0x820 with 2048-byte sectors,
    // around 0x960 with raw 2352-byte ones
    private static bool HeaderHasPceCdMagic(ReadOnlySpan<byte> header) =>
        Head(header, 0x4000).IndexOf(PceCdMagic) >= 0;

    private static bool HeaderHasNeoGeoCdMagic(ReadOnlySpan<byte> header) =>
        Head(header, 0x800).IndexOf(NeoGeoCdMagic) >= 0;

    /// <summary>
    /// Walks the metadata list of a CHD v5: Dreamcast GD-ROM images describe their tracks with
    /// "CHGD" entries where ordinary CDs use "CHT2" / "CHTR".
    /// </summary>
    private static bool HasGdRomMetadata(string filepath, long metaOffset)
    {
        try
        {
            using var fs = File.OpenRead(filepath);
            Span<byte> entry = stackalloc byte[16];
            for (var i = 0; i < 256 && metaOffset > 0 && metaOffset + entry.Length <= fs.Length; i++)
            {
                fs.Position = metaOffset;
                fs.ReadExactly(entry);
                if (entry[..4].SequenceEqual("CHGD"u8)) return true;
                metaOffset = BinaryPrimitives.ReadInt64BigEndian(entry[8..]);
            }
        }
        catch
        {
            // Unreadable metadata: treated as a plain CD
        }
        return false;
    }

    private static string ReadChdType(string filepath)
    {
        try
        {
            long fileLength;
            var raw = new byte[128];
            int read;
            using (var fs = File.OpenRead(filepath))
            {
                fileLength = fs.Length;
                read = fs.ReadAtLeast(raw, raw.Length, throwOnEndOfStream: false);
            }
            ReadOnlySpan<byte> span = raw.AsSpan(0, read);

            if (span.Length < 16 || !SublistEquals(span, 0, ChdMagic))
            {
                return ChdTypeBySize(fileLength);
            }

            var version = BinaryPrimitives.ReadUInt32BigEndian(span[12..]);

            if (version == 5 && span.Length >= 64)
            {
                var unitBytes = BinaryPrimitives.ReadUInt32BigEndian(span[60..]);
                if (unitBytes == 2448)
                {
                    return HasGdRomMetadata(filepath, BinaryPrimitives.ReadInt64BigEndian(span[48..])) ? "gd" : "cd";
                }
                if (unitBytes is 512 or 2048 or 4096) return "dvd";
            }
            else if (version == 4 && span.Length >= 108)
            {
                var flags = BinaryPrimitives.ReadUInt32BigEndian(span[16..]);
                return (flags & 0x2) != 0 ? "cd" : "dvd";
            }

            return ChdTypeBySize(fileLength);
        }
        catch
        {
            try
            {
                return ChdTypeBySize(new FileInfo(filepath).Length);
            }
            catch
            {
                return "cd";
            }
        }
    }

    private static string ChdTypeBySize(long size)
    {
        var mb = size / (1024.0 * 1024.0);
        return mb < 900 ? "cd" : "dvd";
    }

    /// <summary>
    /// Where each data track of the disc starts, in disc order (never empty). Mixed-mode discs
    /// open with an audio track, and a PC-FX disc even carries a PC Engine style warning track
    /// before its real one, so one location is not enough. The tracks come from the CUE sheet
    /// describing the image; a BIN without any CUE is scanned for its data areas instead.
    /// </summary>
    private static List<(string File, long Offset)> LocateDataTracks(string filepath, string fmt)
    {
        if (fmt == "TOC")
        {
            try
            {
                var located = TocSheet.Parse(filepath)
                    .Where(t => !t.IsAudio && t.File != null && File.Exists(t.File))
                    .Select(t => (t.File!, t.Offset))
                    .ToList();
                if (located.Count > 0) return located;

                // Audio only: a CD-i Ready disc hides its data at the very start of track 1
                var first = TocSheet.Parse(filepath).FirstOrDefault(t => t.File != null && File.Exists(t.File));
                if (first != null) return [(first.File!, first.Offset)];
            }
            catch
            {
                // Unreadable TOC: nothing to look into
            }
            return [(filepath, 0)];
        }

        if (fmt is not ("CUE" or "BIN")) return [(filepath, 0)];

        var cuePath = fmt == "CUE" ? filepath : FindCueFor(filepath);
        if (cuePath != null)
        {
            try
            {
                var located = new List<(string, long)>();
                foreach (var track in BinMerger.ParseCue(cuePath))
                {
                    if (track.Mode.Equals("AUDIO", StringComparison.OrdinalIgnoreCase)) continue;
                    if (track.File == null || !File.Exists(track.File)) continue;

                    var start = track.Indexes.FirstOrDefault(i => i.Number == 1)?.Msf.Split(':');
                    long sectors = start is { Length: 3 }
                        ? (int.Parse(start[0]) * 60 + int.Parse(start[1])) * 75 + int.Parse(start[2])
                        : 0;
                    located.Add((track.File, sectors * (track.Mode.Contains("2048") ? 2048 : 2352)));
                }
                if (located.Count > 0) return located;
            }
            catch
            {
                // Unreadable CUE sheet: fall back below
            }
        }

        var dataFile = fmt == "CUE" ? FirstCueFile(filepath) ?? FindPair(filepath, ".bin") ?? filepath : filepath;
        return RawDataTrackStarts(dataFile).Select(offset => (dataFile, offset)).ToList();
    }

    private static string? FirstCueFile(string cuePath)
    {
        try
        {
            return BinMerger.ParseCue(cuePath).Select(t => t.File).FirstOrDefault(f => f != null && File.Exists(f));
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// The CUE sheet describing a BIN: the one with the same name, otherwise one in the same folder
    /// that lists the BIN among its tracks ("Game.cue" for "Game (Track 2).bin").
    /// </summary>
    /// <summary>Total size of the track files a CUE sheet lists: the size of the disc image.</summary>
    private static long? CueImageSize(string cuePath)
    {
        try
        {
            var files = BinMerger.ParseCue(cuePath)
                .Select(t => t.File)
                .OfType<string>()
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(File.Exists)
                .ToList();
            return files.Count > 0 ? files.Sum(f => new FileInfo(f).Length) : null;
        }
        catch
        {
            return null;
        }
    }

    private static long? TocImageSize(string tocPath)
    {
        try
        {
            var files = TocSheet.Parse(tocPath)
                .Select(t => t.File)
                .OfType<string>()
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(File.Exists)
                .ToList();
            return files.Count > 0 ? files.Sum(f => new FileInfo(f).Length) : null;
        }
        catch
        {
            return null;
        }
    }

    public static string? FindCueFor(string binPath)
    {
        if (FindPair(binPath, ".cue") is { } sameName) return sameName;

        try
        {
            var folder = Path.GetDirectoryName(Path.GetFullPath(binPath));
            if (folder == null) return null;

            foreach (var cue in Directory.EnumerateFiles(folder, "*.cue").Take(200))
            {
                try
                {
                    if (new FileInfo(cue).Length < 64 * 1024 &&
                        BinMerger.ParseCue(cue).Any(t => t.File != null && PathUtil.PathsEqual(t.File, binPath)))
                    {
                        return cue;
                    }
                }
                catch
                {
                    // Not a usable CUE sheet
                }
            }
        }
        catch
        {
            // Folder not readable
        }
        return null;
    }

    /// <summary>
    /// Offsets where data begins in a raw 2352-byte image, i.e. each place where audio is
    /// followed by data sectors (recognisable by the 12-byte sync pattern audio does not have).
    /// Returns a single 0 when the file is not such an image or holds no data.
    /// </summary>
    private static List<long> RawDataTrackStarts(string binPath)
    {
        const int sectorSize = 2352;
        const int step = 150; // 2 seconds: tracks are longer than that

        var starts = new List<long>();
        try
        {
            using var fs = File.OpenRead(binPath);
            var sectorCount = fs.Length / sectorSize;
            if (sectorCount == 0 || fs.Length % sectorSize != 0) return [0];

            Span<byte> probe = stackalloc byte[12];
            bool IsData(long sector, Span<byte> buffer)
            {
                fs.Position = sector * sectorSize;
                return fs.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false) == buffer.Length &&
                    buffer.SequenceEqual(SectorSync);
            }

            var previousIsData = IsData(0, probe);
            if (previousIsData) starts.Add(0);

            for (long sector = step; ; sector += step)
            {
                var current = Math.Min(sector, sectorCount - 1);
                var isData = IsData(current, probe);
                if (isData && !previousIsData)
                {
                    // The change happened since the previous sample: narrow it down
                    long low = current - Math.Min(step, current), high = current;
                    while (high - low > 1)
                    {
                        var middle = (low + high) / 2;
                        if (IsData(middle, probe)) high = middle;
                        else low = middle;
                    }
                    starts.Add(high * sectorSize);
                }
                previousIsData = isData;
                if (current == sectorCount - 1) break;
            }
        }
        catch
        {
            // Unreadable file
        }
        return starts.Count > 0 ? starts : [0];
    }

    /// <summary>
    /// PC-FX boot header at the start of one of the data tracks, or 2 seconds further when the
    /// image stores the track's pregap as data sectors.
    /// </summary>
    private static bool AnyTrackHasPcFxMagic(List<(string File, long Offset)> tracks)
    {
        var buffer = new byte[64];
        foreach (var (file, offset) in tracks)
        {
            try
            {
                using var fs = File.OpenRead(file);
                foreach (var start in new[] { offset, offset + 150 * 2352 })
                {
                    if (start >= fs.Length) continue;
                    fs.Position = start;
                    var read = fs.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
                    if (buffer.AsSpan(0, read).IndexOf(PcFxMagic) >= 0) return true;
                }
            }
            catch
            {
                // Unreadable track: try the next one
            }
        }
        return false;
    }

    /// <summary>
    /// Reads the ISO9660 volume at <paramref name="baseOffset"/>: a "PLAYSTATION" system identifier
    /// means PS1 or PS2, told apart by SYSTEM.CNF (BOOT2 = PS2, BOOT or no file = PS1).
    /// </summary>
    /// <returns>"PS1", "PS2", or null when this is not a PlayStation disc.</returns>
    private static string? ProbePlayStation(string file, long baseOffset)
    {
        try
        {
            using var fs = File.OpenRead(file);

            // Cooked 2048-byte sectors, raw Mode 1 (16-byte header), raw Mode 2 XA (24-byte header)
            foreach (var (sectorSize, userData) in new[] { (2048, 0), (2352, 16), (2352, 24) })
            {
                byte[] ReadSector(long lba)
                {
                    var sector = new byte[2048];
                    fs.Position = baseOffset + lba * sectorSize + userData;
                    fs.ReadAtLeast(sector, sector.Length, throwOnEndOfStream: false);
                    return sector;
                }

                if (baseOffset + 17L * sectorSize > fs.Length) continue;
                var pvd = ReadSector(16);
                if (pvd[0] != 0x01 || !pvd.AsSpan(1, 5).SequenceEqual("CD001"u8)) continue;
                if (!pvd.AsSpan(8, 32).StartsWith(Ps2Magic)) return null;

                // Root directory record, then look for SYSTEM.CNF among its entries
                var rootLba = BinaryPrimitives.ReadUInt32LittleEndian(pvd.AsSpan(156 + 2));
                var rootSize = BinaryPrimitives.ReadUInt32LittleEndian(pvd.AsSpan(156 + 10));
                var rootSectors = (int)Math.Min((rootSize + 2047) / 2048, 16);

                for (var s = 0; s < rootSectors; s++)
                {
                    var dir = ReadSector(rootLba + s);
                    for (var pos = 0; pos + 34 <= 2048 && dir[pos] >= 34; pos += dir[pos])
                    {
                        var nameLength = dir[pos + 32];
                        if (pos + 33 + nameLength > 2048) break;
                        if (!dir.AsSpan(pos + 33, nameLength).StartsWith("SYSTEM.CNF"u8)) continue;

                        var config = ReadSector(BinaryPrimitives.ReadUInt32LittleEndian(dir.AsSpan(pos + 2)));
                        return config.AsSpan().IndexOf("BOOT2"u8) >= 0 ? "PS2" : "PS1";
                    }
                }

                // Early PS1 discs boot PSX.EXE without a SYSTEM.CNF
                return "PS1";
            }
        }
        catch
        {
            // Unreadable or truncated image
        }
        return null;
    }

    private static string? FindPair(string filepath, string targetExt)
    {
        var candidate = PathUtil.StripLastExtension(filepath) +
            (targetExt.StartsWith('.') ? targetExt : $".{targetExt}");
        return File.Exists(candidate) ? candidate : null;
    }

    private static string HumanSize(long size)
    {
        double value = size;
        foreach (var unit in new[] { "B", "KB", "MB", "GB" })
        {
            if (value < 1024)
            {
                return $"{value.ToString("F1", CultureInfo.InvariantCulture)} {unit}";
            }
            value /= 1024;
        }
        return $"{value.ToString("F1", CultureInfo.InvariantCulture)} TB";
    }
}
