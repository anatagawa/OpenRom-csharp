// OpenROM — Universal ROM Compression Suite
// C# port of the Dart core by M5 Dev | GPL v3

using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using OpenRom.Core.Internal;

namespace OpenRom.Core;

public sealed class DatInfo
{
    public required string Name { get; init; }

    /// <summary>No-Intro | Redump | Unknown</summary>
    public required string Source { get; init; }
    public required int GameCount { get; init; }
    public required string Url { get; init; }
    public string? StoredPath { get; set; }

    public Dictionary<string, object?> ToJson()
    {
        var json = new Dictionary<string, object?>
        {
            ["name"] = Name,
            ["source"] = Source,
            ["system"] = Name,
            ["game_count"] = GameCount,
            ["url"] = Url,
        };
        if (StoredPath != null) json["stored_path"] = StoredPath;
        return json;
    }
}

public sealed record DatEntry(
    string Name,
    string Description,
    string RomName,
    long Size,
    string Md5,
    string Sha1,
    string Crc,
    string Source = "");

public sealed class RomScanResult
{
    public required string FilePath { get; init; }
    public required string FileName { get; init; }
    public string Crc32 { get; set; } = string.Empty;
    public bool Matched { get; set; }
    public string CanonicalName { get; set; } = string.Empty;
    public string RomName { get; set; } = string.Empty;
    public string DatSource { get; set; } = string.Empty;
    public string Error { get; set; } = string.Empty;

    public string SuggestedFileName => !Matched || RomName.Length == 0 ? FileName : RomName;
}

public sealed class RenameResult
{
    public required string OriginalPath { get; init; }
    public required string NewPath { get; init; }
    public bool Success { get; set; }
    public string Error { get; set; } = string.Empty;
}

public static partial class RomRenamer
{
    private static readonly uint[] Crc32Table = BuildCrc32Table();

    private static readonly HashSet<string> RomExtensions =
    [
        ".smc", ".sfc", ".nes", ".gba", ".gb", ".gbc", ".n64", ".z64", ".v64", ".ndd",
        ".md", ".gen", ".sms", ".gg", ".32x", ".pce", ".iso", ".bin", ".img", ".chd",
        ".ws", ".wsc", ".ngp", ".ngc", ".lnx", ".vb", ".vec", ".a26", ".a52", ".j64",
    ];

    [GeneratedRegex(@"[^a-zA-Z0-9\ ._\-\(\)]")]
    private static partial Regex UnsafeNameCharsRegex();

    private static uint[] BuildCrc32Table()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            var c = i;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            }
            table[i] = c;
        }
        return table;
    }

    /// <summary>CRC-32 (IEEE). Pass the previous result as <paramref name="crc"/> to continue a running checksum.</summary>
    public static uint GetCrc32(ReadOnlySpan<byte> bytes, uint crc = 0)
    {
        var c = crc ^ 0xFFFFFFFF;
        foreach (var b in bytes)
        {
            c = Crc32Table[(c ^ b) & 0xFF] ^ (c >> 8);
        }
        return c ^ 0xFFFFFFFF;
    }

    public static string GetDatsDir()
    {
        var datsDir = Path.Combine(AppConfig.GetConfigDirectory(), "dats");
        Directory.CreateDirectory(datsDir);
        return datsDir;
    }

    private static XmlReader OpenDat(string datPath) =>
        XmlReader.Create(datPath, new XmlReaderSettings
        {
            // DATs carry a Logiqx DOCTYPE; skip it without fetching anything
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null,
        });

    private static DatInfo ReadDatHeader(string datPath)
    {
        var datName = string.Empty;
        var datUrl = string.Empty;
        var gameCount = 0;
        var headerFound = false;
        string? currentTag = null;

        using (var reader = OpenDat(datPath))
        {
            while (reader.Read())
            {
                switch (reader.NodeType)
                {
                    case XmlNodeType.Element:
                        currentTag = reader.Name;
                        if (reader.Name == "game") gameCount++;
                        break;

                    case XmlNodeType.Text:
                        if (currentTag == "name" && datName.Length == 0)
                        {
                            datName = reader.Value.Trim();
                        }
                        else if (currentTag == "url" && datUrl.Length == 0)
                        {
                            datUrl = reader.Value.Trim();
                        }
                        break;

                    case XmlNodeType.EndElement:
                        if (reader.Name == "header") headerFound = true;
                        currentTag = null;
                        break;
                }
            }
        }

        if (!headerFound && datName.Length == 0)
        {
            datName = Path.GetFileName(datPath);
        }

        string source;
        if (datUrl.Contains("no-intro", StringComparison.OrdinalIgnoreCase))
        {
            source = "No-Intro";
        }
        else if (datUrl.Contains("redump", StringComparison.OrdinalIgnoreCase))
        {
            source = "Redump";
        }
        else
        {
            source = "Unknown";
        }

        return new DatInfo { Name = datName, Source = source, GameCount = gameCount, Url = datUrl };
    }

    /// <summary>Copies a No-Intro / Redump DAT into the OpenROM config folder.</summary>
    public static DatInfo ImportDat(string datPath)
    {
        if (!File.Exists(datPath))
        {
            throw new ArgumentException($"File not found: {datPath}");
        }

        var info = ReadDatHeader(datPath);
        var safeName = UnsafeNameCharsRegex().Replace(info.Name, "_");
        var storedPath = Path.Combine(GetDatsDir(), $"{safeName}.dat");
        File.Copy(datPath, storedPath, overwrite: true);

        info.StoredPath = storedPath;
        return info;
    }

    public static List<DatInfo> ListDats()
    {
        var result = new List<DatInfo>();
        var datsDir = GetDatsDir();

        foreach (var path in Directory.EnumerateFiles(datsDir).Order(StringComparer.Ordinal))
        {
            if (!path.EndsWith(".dat", StringComparison.Ordinal)) continue;
            try
            {
                var info = ReadDatHeader(path);
                info.StoredPath = path;
                result.Add(info);
            }
            catch
            {
                // Unreadable DAT: leave it out of the list
            }
        }
        return result;
    }

    public static void RemoveDat(string storedPath)
    {
        if (File.Exists(storedPath))
        {
            File.Delete(storedPath);
        }
    }

    /// <summary>Lower-case, 8-digit hexadecimal CRC-32 of a file.</summary>
    public static string CalcCrc32(string filepath, Action<double>? onProgress = null)
    {
        using var fs = File.OpenRead(filepath);
        var fileSize = fs.Length;
        long bytesRead = 0;
        var buffer = new byte[1024 * 1024];
        uint crc = 0;

        int read;
        while ((read = fs.Read(buffer, 0, buffer.Length)) > 0)
        {
            crc = GetCrc32(buffer.AsSpan(0, read), crc);
            bytesRead += read;
            if (onProgress != null && fileSize > 0)
            {
                onProgress(bytesRead / (double)fileSize * 100.0);
            }
        }

        return crc.ToString("x8", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Indexes a DAT by "crc_size" and, for the first ROM carrying a given checksum, by "crc" alone.
    /// </summary>
    public static Dictionary<string, DatEntry> LoadDatIndex(string datPath)
    {
        var index = new Dictionary<string, DatEntry>();
        var currentGameName = string.Empty;
        var currentDesc = string.Empty;
        var inDescription = false;

        using var reader = OpenDat(datPath);
        while (reader.Read())
        {
            switch (reader.NodeType)
            {
                case XmlNodeType.Element when reader.Name == "game":
                    currentGameName = reader.GetAttribute("name") ?? string.Empty;
                    currentDesc = string.Empty;
                    break;

                case XmlNodeType.Element when reader.Name == "description":
                    inDescription = !reader.IsEmptyElement;
                    break;

                case XmlNodeType.Element when reader.Name == "rom":
                    var crcAttr = reader.GetAttribute("crc");
                    if (crcAttr == null) break;

                    var crc = crcAttr.Trim().ToLowerInvariant().PadLeft(8, '0');
                    var size = long.TryParse(
                        reader.GetAttribute("size"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s)
                        ? s
                        : 0;

                    var item = new DatEntry(
                        Name: currentGameName,
                        Description: currentDesc.Length > 0 ? currentDesc : currentGameName,
                        RomName: reader.GetAttribute("name") ?? string.Empty,
                        Size: size,
                        Md5: (reader.GetAttribute("md5") ?? string.Empty).Trim().ToLowerInvariant(),
                        Sha1: (reader.GetAttribute("sha1") ?? string.Empty).Trim().ToLowerInvariant(),
                        Crc: crc);

                    index[$"{crc}_{size}"] = item;
                    index.TryAdd(crc, item);
                    break;

                case XmlNodeType.Text when inDescription:
                    currentDesc = reader.Value.Trim();
                    break;

                case XmlNodeType.EndElement when reader.Name == "description":
                    inDescription = false;
                    break;
            }
        }

        return index;
    }

    private static DatEntry? FindInIndex(Dictionary<string, DatEntry> index, string crc32, long fileSize)
    {
        if (index.TryGetValue($"{crc32}_{fileSize}", out var exact)) return exact;
        if (index.TryGetValue($"{crc32}_0", out var unsized)) return unsized;
        if (index.TryGetValue(crc32, out var item) && (item.Size == 0 || item.Size == fileSize))
        {
            return item;
        }
        return null;
    }

    /// <param name="onProgress">
    /// Receives (file name, hashing percent). Also used once per unreadable DAT with a "[WARN] ..." message and 0.
    /// </param>
    public static List<RomScanResult> ScanFolder(
        string folder,
        IEnumerable<string> datPaths,
        Action<string, double>? onProgress = null,
        Action<RomScanResult>? onResult = null)
    {
        if (!Directory.Exists(folder))
        {
            throw new ArgumentException($"Folder not found: {folder}");
        }

        var globalIndex = new Dictionary<string, DatEntry>();

        foreach (var dp in datPaths)
        {
            try
            {
                var datSource = ReadDatHeader(dp).Source;
                foreach (var (key, item) in LoadDatIndex(dp))
                {
                    globalIndex.TryAdd(key, item with { Source = datSource });
                }
            }
            catch (Exception e)
            {
                onProgress?.Invoke($"[WARN] Skipped unreadable DAT: {Path.GetFileName(dp)} ({e.Message})", 0.0);
            }
        }

        var files = Directory.EnumerateFiles(folder)
            .Select(f => Path.GetFileName(f))
            .Where(f => RomExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
            .Order(StringComparer.Ordinal)
            .ToList();

        var results = new List<RomScanResult>();
        foreach (var fname in files)
        {
            var fpath = Path.Combine(folder, fname);
            var result = new RomScanResult { FilePath = fpath, FileName = fname };

            try
            {
                result.Crc32 = CalcCrc32(fpath, pct => onProgress?.Invoke(fname, pct));

                var item = FindInIndex(globalIndex, result.Crc32, new FileInfo(fpath).Length);
                if (item != null)
                {
                    result.Matched = true;
                    result.CanonicalName = item.Name;
                    result.RomName = item.RomName;
                    result.DatSource = item.Source;
                }
            }
            catch (Exception e)
            {
                result.Error = e.Message;
            }

            results.Add(result);
            onResult?.Invoke(result);
        }

        return results;
    }

    public static List<RenameResult> RenameRoms(
        IEnumerable<RomScanResult> results,
        bool dryRun = true,
        Action<RenameResult>? onRenamed = null)
    {
        var renameResults = new List<RenameResult>();

        foreach (var scan in results)
        {
            if (!scan.Matched) continue;
            if (scan.FileName == scan.SuggestedFileName) continue;

            var folder = Path.GetDirectoryName(scan.FilePath) ?? string.Empty;
            var newPath = Path.Combine(folder, scan.SuggestedFileName);
            var r = new RenameResult { OriginalPath = scan.FilePath, NewPath = newPath };

            try
            {
                if (dryRun)
                {
                    r.Success = true;
                }
                else if (File.Exists(newPath) && !PathUtil.PathsEqual(newPath, scan.FilePath))
                {
                    r.Error = $"Target already exists: {scan.SuggestedFileName}";
                }
                else
                {
                    File.Move(scan.FilePath, newPath);
                    r.Success = true;
                }
            }
            catch (Exception e)
            {
                r.Error = e.Message;
            }

            renameResults.Add(r);
            onRenamed?.Invoke(r);
        }

        return renameResults;
    }
}
