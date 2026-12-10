// OpenROM — Universal ROM Compression Suite
// C# port of the Dart patcher library by M5 Dev | GPL v3

using System.Buffers.Binary;
using System.Text;
using OpenRom.Core.Internal;

namespace OpenRom.Core.Patching;

/// <summary>Creates patches by comparing an original and a modified ROM.</summary>
public static class PatchBuilder
{
    /// <summary>Formats offered to the user, in display order.</summary>
    public static readonly IReadOnlyList<string> Formats =
        ["xdelta", "IPS", "IPS32", "BPS", "UPS", "EBP", "PPF3", "APS (GBA)", "APS (N64)", "DCP"];

    private const string DefaultDescription = "Created with OpenROM";

    /// <summary>File extension (with the dot) of patches in <paramref name="format"/>.</summary>
    public static string ExtensionFor(string format) => format.ToLowerInvariant() switch
    {
        "ips" => ".ips",
        "ips32" => ".ips32",
        "bps" => ".bps",
        "ups" => ".ups",
        "ebp" => ".ebp",
        "ppf" or "ppf3" => ".ppf",
        "aps (gba)" or "aps_gba" or "aps (n64)" or "aps_n64" or "aps" => ".aps",
        "dcp" => ".dcp",
        _ => ".xdelta",
    };

    /// <summary>DCP patches compare two extracted disc folders instead of two files.</summary>
    public static bool ComparesFolders(string format) => format.Equals("dcp", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Builds a patch turning <paramref name="originalPath"/> into <paramref name="modifiedPath"/>.
    /// File-based formats also get a "&lt;patch&gt;.json" manifest identifying both ROMs.
    /// </summary>
    /// <param name="format">One of <see cref="Formats"/> (case-insensitive).</param>
    /// <exception cref="PatchException">Missing input, unsupported format or format limit exceeded.</exception>
    public static PatchBuildReport Build(string originalPath, string modifiedPath, string outputPath, string format)
    {
        var key = format.ToLowerInvariant();

        if (key == "dcp")
        {
            if (!Directory.Exists(originalPath)) throw new PatchException($"Original directory not found: {originalPath}");
            if (!Directory.Exists(modifiedPath)) throw new PatchException($"Modified directory not found: {modifiedPath}");
            new DcpBuilder(originalPath, modifiedPath, outputPath).Build();
        }
        else
        {
            if (!File.Exists(originalPath)) throw new PatchException($"Original ROM file not found: {originalPath}");
            if (!File.Exists(modifiedPath)) throw new PatchException($"Modified ROM file not found: {modifiedPath}");
            if (PathUtil.PathsEqual(outputPath, originalPath) || PathUtil.PathsEqual(outputPath, modifiedPath))
            {
                throw new PatchException("The patch file must be different from both ROMs.");
            }

            if (key == "xdelta")
            {
                BuildXdelta(originalPath, modifiedPath, outputPath);
            }
            else
            {
                var original = File.ReadAllBytes(originalPath);
                var modified = File.ReadAllBytes(modifiedPath);
                var patch = key switch
                {
                    "ips" => BuildIps(original, modified, wide: false, truncate: true),
                    // EBP is IPS with optional JSON metadata after the EOF marker
                    "ebp" => BuildIps(original, modified, wide: false, truncate: false),
                    "ips32" => BuildIps(original, modified, wide: true, truncate: true),
                    "bps" => BuildBps(original, modified),
                    "ups" => BuildUps(original, modified),
                    "ppf" or "ppf3" => BuildPpf(original, modified),
                    "aps_gba" or "aps (gba)" => BuildApsGba(original, modified),
                    "aps_n64" or "aps (n64)" or "aps" => BuildApsN64(original, modified),
                    _ => throw new PatchException($"Unsupported output format: {format}"),
                };
                File.WriteAllBytes(outputPath, patch);
            }
        }

        if (!File.Exists(outputPath)) throw new PatchException("Patch file was not generated.");

        string? manifestPath = null;
        if (key != "dcp")
        {
            new PatchManifest(format.ToUpperInvariant(), RomIdentity.FromFile(originalPath), RomIdentity.FromFile(modifiedPath))
                .WriteForPatch(outputPath);
            manifestPath = PatchManifest.SidecarPath(outputPath);
        }

        return new PatchBuildReport(format.ToUpperInvariant(), new FileInfo(outputPath).Length, outputPath, manifestPath);
    }

    // ---- Shared record scanner ----

    /// <summary>
    /// Finds the end of the run of changed bytes starting at <paramref name="start"/>. Short
    /// stretches of unchanged bytes are absorbed when another change follows within
    /// <paramref name="lookahead"/> bytes, which is cheaper than opening a new record.
    /// </summary>
    private static int FindRecordEnd(byte[] original, byte[] modified, int start, int maxLength, int lookahead)
    {
        bool Differs(int i) => i >= original.Length || modified[i] != original[i];

        var end = start;
        while (end < modified.Length && end - start < maxLength)
        {
            if (!Differs(end))
            {
                var keepGoing = false;
                for (var ahead = 1; ahead < lookahead && end + ahead < modified.Length; ahead++)
                {
                    if (Differs(end + ahead))
                    {
                        keepGoing = true;
                        break;
                    }
                }
                if (!keepGoing) break;
            }
            end++;
        }
        return end;
    }

    /// <summary>Runs of 8+ identical bytes are stored run-length encoded.</summary>
    private static bool IsRun(byte[] data, int start, int end) =>
        end - start >= 8 && data.AsSpan(start, end - start).IndexOfAnyExcept(data[start]) < 0;

    private static void WriteBigEndian(Stream stream, long value, int byteCount)
    {
        for (var shift = (byteCount - 1) * 8; shift >= 0; shift -= 8) stream.WriteByte((byte)(value >> shift));
    }

    private static void WriteLittleEndian(Stream stream, long value, int byteCount)
    {
        for (var i = 0; i < byteCount; i++) stream.WriteByte((byte)(value >> (i * 8)));
    }

    // ---- IPS / IPS32 / EBP ----

    private static byte[] BuildIps(byte[] original, byte[] modified, bool wide, bool truncate)
    {
        if (!wide && (original.Length > 0xFFFFFF || modified.Length > 0xFFFFFF))
        {
            throw new PatchException("File too large for IPS format. Use xdelta instead.");
        }

        var offsetSize = wide ? 4 : 3;
        var eofMarker = wide ? 0x45454F46 : 0x454F46;

        using var patch = new MemoryStream();
        patch.Write(wide ? "IPS32"u8 : "PATCH"u8);

        var pos = 0;
        while (pos < modified.Length)
        {
            if (pos < original.Length && modified[pos] == original[pos])
            {
                pos++;
                continue;
            }

            // A record offset spelling "EOF" would end the patch: start one byte earlier
            var offset = pos == eofMarker ? pos - 1 : pos;
            var end = FindRecordEnd(original, modified, offset, maxLength: 0xFFFF, lookahead: 3);

            WriteBigEndian(patch, offset, offsetSize);
            if (IsRun(modified, offset, end))
            {
                WriteBigEndian(patch, 0, 2);
                WriteBigEndian(patch, end - offset, 2);
                patch.WriteByte(modified[offset]);
            }
            else
            {
                WriteBigEndian(patch, end - offset, 2);
                patch.Write(modified, offset, end - offset);
            }
            pos = end;
        }

        patch.Write(wide ? "EEOF"u8 : "EOF"u8);

        // IPS cannot shrink a file by itself: the truncation extension carries the new size
        if (truncate && modified.Length < original.Length)
        {
            WriteBigEndian(patch, modified.Length, offsetSize);
        }
        return patch.ToArray();
    }

    // ---- UPS / BPS ----

    private static void EncodeNumber(Stream stream, long value)
    {
        while (true)
        {
            var x = (byte)(value & 0x7f);
            value >>= 7;
            if (value == 0)
            {
                stream.WriteByte((byte)(x | 0x80));
                break;
            }
            stream.WriteByte(x);
            value--;
        }
    }

    /// <summary>Appends the source, target and whole-patch CRC32 trailer shared by UPS and BPS.</summary>
    private static byte[] WithChecksums(MemoryStream patch, byte[] original, byte[] modified)
    {
        WriteLittleEndian(patch, Checksums.Crc32(original), 4);
        WriteLittleEndian(patch, Checksums.Crc32(modified), 4);
        WriteLittleEndian(patch, Checksums.Crc32(patch.GetBuffer().AsSpan(0, (int)patch.Length)), 4);
        return patch.ToArray();
    }

    private static byte[] BuildUps(byte[] original, byte[] modified)
    {
        using var patch = new MemoryStream();
        patch.Write("UPS1"u8);
        EncodeNumber(patch, original.Length);
        EncodeNumber(patch, modified.Length);

        byte Xor(int i) => (byte)((i < original.Length ? original[i] : 0) ^ modified[i]);

        var currentOffset = 0;
        var i = 0;
        while (i < modified.Length)
        {
            if (Xor(i) == 0)
            {
                i++;
                continue;
            }

            EncodeNumber(patch, i - currentOffset);
            while (i < modified.Length && Xor(i) != 0)
            {
                patch.WriteByte(Xor(i));
                i++;
            }
            patch.WriteByte(0x00);
            currentOffset = i + 1;
        }

        return WithChecksums(patch, original, modified);
    }

    private static byte[] BuildBps(byte[] original, byte[] modified)
    {
        using var patch = new MemoryStream();
        patch.Write("BPS1"u8);
        EncodeNumber(patch, original.Length);
        EncodeNumber(patch, modified.Length);
        EncodeNumber(patch, 0); // no metadata

        bool Same(int i) => i < original.Length && modified[i] == original[i];

        var pos = 0;
        while (pos < modified.Length)
        {
            var matchLen = 0;
            while (pos + matchLen < modified.Length && Same(pos + matchLen)) matchLen++;
            if (matchLen > 0)
            {
                EncodeNumber(patch, ((long)(matchLen - 1) << 2) | 0); // SOURCE_READ
                pos += matchLen;
            }

            var diffLen = 0;
            while (pos + diffLen < modified.Length && !Same(pos + diffLen)) diffLen++;
            if (diffLen > 0)
            {
                EncodeNumber(patch, ((long)(diffLen - 1) << 2) | 1); // TARGET_READ
                patch.Write(modified, pos, diffLen);
                pos += diffLen;
            }
        }

        return WithChecksums(patch, original, modified);
    }

    // ---- PPF 3.0 ----

    private static byte[] BuildPpf(byte[] original, byte[] modified, string description = DefaultDescription, byte imageType = 0)
    {
        using var patch = new MemoryStream();

        // Standard 60-byte PPF3 header
        patch.Write("PPF30"u8);
        patch.WriteByte(0x02); // encoding method: PPF 3.0
        var desc = Enumerable.Repeat((byte)0x20, 50).ToArray();
        Encoding.ASCII.GetBytes(description.Length > 50 ? description[..50] : description).CopyTo(desc, 0);
        patch.Write(desc);
        patch.WriteByte(imageType); // 0 = BIN, 1 = GI
        patch.WriteByte(0x00); // no block check
        patch.WriteByte(0x00); // no undo data
        patch.WriteByte(0x00);

        var pos = 0;
        while (pos < modified.Length)
        {
            if (pos < original.Length && modified[pos] == original[pos])
            {
                pos++;
                continue;
            }

            var end = FindRecordEnd(original, modified, pos, maxLength: 255, lookahead: 4);
            WriteLittleEndian(patch, pos, 8);
            patch.WriteByte((byte)(end - pos));
            patch.Write(modified, pos, end - pos);
            pos = end;
        }

        return patch.ToArray();
    }

    // ---- APS (GBA) ----

    private static byte[] BuildApsGba(byte[] original, byte[] modified)
    {
        const int chunkSize = 65536;

        using var patch = new MemoryStream();
        patch.Write("APS1"u8);
        WriteLittleEndian(patch, original.Length, 4);
        WriteLittleEndian(patch, modified.Length, 4);

        var origChunk = new byte[chunkSize];
        var modChunk = new byte[chunkSize];
        var xorChunk = new byte[chunkSize];

        static void LoadChunk(byte[] source, int offset, byte[] chunk)
        {
            Array.Clear(chunk);
            if (offset < source.Length)
            {
                source.AsSpan(offset, Math.Min(chunk.Length, source.Length - offset)).CopyTo(chunk);
            }
        }

        for (var offset = 0; offset < Math.Max(original.Length, modified.Length); offset += chunkSize)
        {
            LoadChunk(original, offset, origChunk);
            LoadChunk(modified, offset, modChunk);
            if (origChunk.AsSpan().SequenceEqual(modChunk)) continue;

            for (var i = 0; i < chunkSize; i++) xorChunk[i] = (byte)(origChunk[i] ^ modChunk[i]);

            WriteLittleEndian(patch, offset, 4);
            WriteLittleEndian(patch, Checksums.Crc16(origChunk), 2);
            WriteLittleEndian(patch, Checksums.Crc16(modChunk), 2);
            patch.Write(xorChunk);
        }

        return patch.ToArray();
    }

    // ---- APS (N64) ----

    private static byte[] BuildApsN64(byte[] original, byte[] modified, string description = DefaultDescription)
    {
        using var patch = new MemoryStream();
        patch.Write("APS10"u8);

        // Type 1 embeds the cartridge header so the patcher can refuse the wrong ROM. It only
        // makes sense for N64 images (.z64 starts with 0x80, byte-swapped .v64 with 0x37): the
        // Dart original writes it for any file, producing patches its own patcher then rejects.
        var hasN64Header = original.Length >= 0x40 && original[0] is 0x80 or 0x37;
        patch.WriteByte((byte)(hasN64Header ? 1 : 0));
        patch.WriteByte(0); // simple encoding

        var desc = new byte[50];
        Encoding.ASCII.GetBytes(description.Length > 50 ? description[..50] : description).CopyTo(desc, 0);
        patch.Write(desc);

        if (hasN64Header)
        {
            // 0x37 as first byte = byte-swapped (.v64) image
            var swapped = original[0] == 0x37;
            patch.WriteByte((byte)(swapped ? 0 : 1));

            // Cartridge id, stored big-endian
            patch.WriteByte(original[swapped ? 0x3d : 0x3c]);
            patch.WriteByte(original[swapped ? 0x3c : 0x3d]);
            // Country code
            patch.WriteByte(original[swapped ? 0x3f : 0x3e]);

            var crc = original[0x10..0x18];
            if (swapped)
            {
                for (var i = 0; i < crc.Length; i += 2) (crc[i], crc[i + 1]) = (crc[i + 1], crc[i]);
            }
            patch.Write(crc);
            patch.Write(stackalloc byte[5]); // reserved
        }

        WriteLittleEndian(patch, modified.Length, 4);

        var pos = 0;
        while (pos < modified.Length)
        {
            if (pos < original.Length && modified[pos] == original[pos])
            {
                pos++;
                continue;
            }

            var end = FindRecordEnd(original, modified, pos, maxLength: 255, lookahead: 4);
            WriteLittleEndian(patch, pos, 4);
            if (IsRun(modified, pos, end))
            {
                patch.WriteByte(0x00); // size 0 = RLE record
                patch.WriteByte(modified[pos]);
                patch.WriteByte((byte)(end - pos));
            }
            else
            {
                patch.WriteByte((byte)(end - pos));
                patch.Write(modified, pos, end - pos);
            }
            pos = end;
        }

        return patch.ToArray();
    }

    // ---- xdelta (external tool) ----

    private static void BuildXdelta(string originalPath, string modifiedPath, string outputPath)
    {
        var binary = RomPatcher.RequireXdelta3();
        var result = ProcessRunner.Run(binary, ["-e", "-f", "-s", originalPath, modifiedPath, outputPath]);
        if (result.ExitCode != 0)
        {
            throw new PatchException($"xdelta3 creation failed: {result.StdErr.Trim()}");
        }
    }
}
