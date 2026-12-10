// OpenROM — Universal ROM Compression Suite
// C# port of the Dart core by M5 Dev | GPL v3

using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using ICSharpCode.SharpZipLib.BZip2;
using OpenRom.Core.Internal;

namespace OpenRom.Core;

/// <summary>Mode-1 EDC and ECC P/Q recalculation primitives (ported from ecmlib / Neill Corlett).</summary>
public sealed class EccEdc
{
    private readonly byte[] _eccFLut = new byte[256];
    private readonly byte[] _eccBLut = new byte[256];
    private readonly uint[] _edcLut = new uint[256];

    public EccEdc()
    {
        for (var i = 0; i < 256; i++)
        {
            var edc = (uint)i;
            var j = ((i << 1) ^ ((i & 0x80) != 0 ? 0x11D : 0)) & 0xFF;
            _eccFLut[i] = (byte)j;
            _eccBLut[i ^ j] = (byte)i;
            for (var c = 0; c < 8; c++)
            {
                edc = (edc >> 1) ^ ((edc & 1) != 0 ? 0xD8018001 : 0);
            }
            _edcLut[i] = edc;
        }
    }

    public uint GenerateEdc(ReadOnlySpan<byte> data)
    {
        uint edc = 0;
        foreach (var b in data)
        {
            edc = (edc >> 8) ^ _edcLut[(edc ^ b) & 0xFF];
        }
        return edc;
    }

    public void GenerateEccPq(
        ReadOnlySpan<byte> address,
        ReadOnlySpan<byte> data,
        Span<byte> ecc,
        int majorCount,
        int minorCount,
        int majorMult,
        int minorInc)
    {
        var size = majorCount * minorCount;
        for (var major = 0; major < majorCount; major++)
        {
            var index = (major >> 1) * majorMult + (major & 1);
            byte eccA = 0;
            byte eccB = 0;
            for (var minor = 0; minor < minorCount; minor++)
            {
                var temp = index < 4 ? address[index] : data[index - 4];
                index += minorInc;
                if (index >= size)
                {
                    index -= size;
                }
                eccB ^= temp;
                eccA = _eccFLut[eccA ^ temp];
            }
            eccA = _eccBLut[_eccFLut[eccA] ^ eccB];
            ecc[major] = eccA;
            ecc[major + majorCount] = (byte)(eccA ^ eccB);
        }
    }

    /// <summary>Recalculates EDC and ECC P/Q fields for a 2352-byte Mode-1 raw sector.</summary>
    public void RecalculateSector(Span<byte> sector)
    {
        if (sector.Length < 2352) return;

        // 1. Calculate EDC over sector[0x00..0x810]
        BinaryPrimitives.WriteUInt32LittleEndian(sector[0x810..], GenerateEdc(sector[..0x810]));

        // 2. Clear reserved bytes 0x814..0x81C
        sector[0x814..0x81C].Clear();

        Span<byte> address = stackalloc byte[4];
        sector[0x0C..0x10].CopyTo(address);

        // 3. Generate ECC P (172 bytes at 0x81C..0x8C8)
        Span<byte> eccP = stackalloc byte[172];
        GenerateEccPq(address, sector[0x10..0x81C], eccP, majorCount: 86, minorCount: 24, majorMult: 2, minorInc: 86);
        eccP.CopyTo(sector[0x81C..]);

        // 4. Generate ECC Q (104 bytes at 0x8C8..0x930), which covers ECC P
        Span<byte> eccQ = stackalloc byte[104];
        GenerateEccPq(address, sector[0x10..0x8C8], eccQ, majorCount: 52, minorCount: 43, majorMult: 86, minorInc: 88);
        eccQ.CopyTo(sector[0x8C8..]);
    }
}

/// <summary>bsdiff 4.0 binary delta patch generator.</summary>
public sealed class BsdiffEncoder
{
    /// <summary>Encodes <paramref name="oldData"/> and <paramref name="newData"/> into a standard BSDIFF40 patch.</summary>
    public byte[] Encode(byte[] oldData, byte[] newData)
    {
        var oldLen = oldData.Length;
        var newLen = newData.Length;

        var suffixes = BuildSuffixArray(oldData);

        using var controlBuf = new MemoryStream();
        using var diffBuf = new MemoryStream();
        using var extraBuf = new MemoryStream();

        var scan = 0;
        var len = 0;
        var pos = 0;
        var lastscan = 0;
        var lastpos = 0;
        var lastoffset = 0;

        while (scan < newLen)
        {
            var oldscore = 0;
            var scancount = scan + len;

            for (scan += len; scan < newLen; scan++)
            {
                (len, pos) = Search(suffixes, oldData, newData, scan, 0, oldLen);

                for (; scancount < scan + len; scancount++)
                {
                    if (scancount + lastoffset < oldLen &&
                        oldData[scancount + lastoffset] == newData[scancount])
                    {
                        oldscore++;
                    }
                }

                if ((len == oldscore && len != 0) || len > oldscore + 8)
                {
                    break;
                }

                if (scan + lastoffset < oldLen &&
                    oldData[scan + lastoffset] == newData[scan])
                {
                    oldscore--;
                }
            }

            if (len != oldscore || scan == newLen)
            {
                var s = 0;
                var sf = 0;
                var lenf = 0;

                for (var i = 0; lastscan + i < scan && lastpos + i < oldLen;)
                {
                    if (oldData[lastpos + i] == newData[lastscan + i]) s++;
                    i++;
                    if (s * 2 - i > sf * 2 - lenf)
                    {
                        sf = s;
                        lenf = i;
                    }
                }

                var lenb = 0;
                if (scan < newLen)
                {
                    s = 0;
                    var sb = 0;
                    for (var i = 1; scan >= lastscan + i && pos >= i; i++)
                    {
                        if (oldData[pos - i] == newData[scan - i]) s++;
                        if (s * 2 - i > sb * 2 - lenb)
                        {
                            sb = s;
                            lenb = i;
                        }
                    }
                }

                if (lastscan + lenf > scan - lenb)
                {
                    var overlap = lastscan + lenf - (scan - lenb);
                    s = 0;
                    var ss = 0;
                    var lens = 0;
                    for (var i = 0; i < overlap; i++)
                    {
                        if (newData[lastscan + lenf - overlap + i] ==
                            oldData[lastpos + lenf - overlap + i])
                        {
                            s++;
                        }
                        if (newData[lastscan + lenf - overlap + i] ==
                            oldData[pos - lenb + i])
                        {
                            s--;
                        }
                        if (s > ss)
                        {
                            ss = s;
                            lens = i + 1;
                        }
                    }
                    lenf += lens - overlap;
                    lenb -= lens;
                }

                for (var i = 0; i < lenf; i++)
                {
                    diffBuf.WriteByte((byte)(newData[lastscan + i] - oldData[lastpos + i]));
                }

                var extraLen = scan - lenb - (lastscan + lenf);
                extraBuf.Write(newData, lastscan + lenf, extraLen);

                WriteOffT(controlBuf, lenf);
                WriteOffT(controlBuf, extraLen);
                WriteOffT(controlBuf, pos - lenb - (lastpos + lenf));

                lastscan = scan - lenb;
                lastpos = pos - lenb;
                lastoffset = pos - scan;
            }
        }

        var compressedCtrl = BZip2Compress(controlBuf);
        var compressedDiff = BZip2Compress(diffBuf);
        var compressedExtra = BZip2Compress(extraBuf);

        using var patch = new MemoryStream();
        patch.Write("BSDIFF40"u8);
        WriteOffT(patch, compressedCtrl.Length);
        WriteOffT(patch, compressedDiff.Length);
        WriteOffT(patch, newLen);
        patch.Write(compressedCtrl);
        patch.Write(compressedDiff);
        patch.Write(compressedExtra);
        return patch.ToArray();
    }

    private static byte[] BZip2Compress(MemoryStream source)
    {
        using var output = new MemoryStream();
        using (var bz = new BZip2OutputStream(output) { IsStreamOwner = false })
        {
            source.Position = 0;
            source.CopyTo(bz);
        }
        return output.ToArray();
    }

    // bsdiff's off_t: 8 bytes, little-endian magnitude, sign in the top bit
    private static void WriteOffT(Stream target, long val)
    {
        Span<byte> buf = stackalloc byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(buf, Math.Abs(val));
        buf[7] &= 0x7F;
        if (val < 0) buf[7] |= 0x80;
        target.Write(buf);
    }

    /// <summary>
    /// Start offsets of every suffix of <paramref name="data"/> in lexicographic order
    /// (a suffix that is a prefix of another sorts first).
    /// </summary>
    /// <remarks>
    /// The Dart original sorts with a direct suffix comparison, which is quadratic on
    /// repetitive data. Prefix doubling yields the same order in O(n log² n).
    /// </remarks>
    internal static int[] BuildSuffixArray(ReadOnlySpan<byte> data)
    {
        var n = data.Length;
        var sa = new int[n];
        if (n == 0) return sa;

        var rank = new int[n];
        var next = new int[n];
        for (var i = 0; i < n; i++)
        {
            sa[i] = i;
            rank[i] = data[i];
        }

        for (var k = 1; ; k <<= 1)
        {
            var r = rank;
            var step = k;
            int Compare(int a, int b)
            {
                if (r[a] != r[b]) return r[a].CompareTo(r[b]);
                var ra = a + step < n ? r[a + step] : -1;
                var rb = b + step < n ? r[b + step] : -1;
                return ra.CompareTo(rb);
            }

            Array.Sort(sa, Compare);

            next[sa[0]] = 0;
            for (var i = 1; i < n; i++)
            {
                next[sa[i]] = next[sa[i - 1]] + (Compare(sa[i - 1], sa[i]) < 0 ? 1 : 0);
            }
            (rank, next) = (next, rank);

            if (rank[sa[n - 1]] == n - 1 || step >= n) break;
        }

        return sa;
    }

    private static (int Length, int Position) Search(
        int[] suffixes, byte[] oldData, byte[] newData, int newPos, int st, int en)
    {
        if (suffixes.Length == 0) return (0, 0);

        while (en - st >= 2)
        {
            var m = st + (en - st) / 2;
            if (Compare(oldData, suffixes[m], newData, newPos) < 0)
            {
                st = m;
            }
            else
            {
                en = m;
            }
        }

        var other = en < suffixes.Length ? en : st;
        var x = MatchLength(oldData, suffixes[st], newData, newPos);
        var y = MatchLength(oldData, suffixes[other], newData, newPos);
        return x > y ? (x, suffixes[st]) : (y, suffixes[other]);
    }

    private static int MatchLength(byte[] oldData, int oldPos, byte[] newData, int newPos) =>
        oldData.AsSpan(oldPos).CommonPrefixLength(newData.AsSpan(newPos));

    private static int Compare(byte[] oldData, int oldPos, byte[] newData, int newPos) =>
        oldData.AsSpan(oldPos).SequenceCompareTo(newData.AsSpan(newPos));
}

public sealed record IsoDirEntry(string FileName, int Lba, int Size);

/// <summary>Reads the ISO9660 root directory from raw 2352-byte sector BIN tracks.</summary>
public static class Iso9660Reader
{
    public const int SectorRaw = 2352;
    public const int SectorData = 2048;
    public const int DataOffset = 0x10;

    /// <summary>Files of the root directory, in on-disc order.</summary>
    public static OrderedDictionary<string, IsoDirEntry> ReadRootDir(string binFile)
    {
        using var fs = File.OpenRead(binFile);

        var pvd = ReadPayload(fs, 16, 1);

        // Check CD001 magic
        if (pvd[0] != 0x01 || !pvd.AsSpan(1, 5).SequenceEqual("CD001"u8))
        {
            throw new InvalidDataException("Not a valid ISO9660 image (missing CD001 PVD at LBA 16).");
        }

        var rootRec = pvd.AsSpan(156, 34);
        var rootLba = ReadInt32(rootRec, 2);
        var rootSize = ReadInt32(rootRec, 10);

        var nSectors = (rootSize + SectorData - 1) / SectorData;
        var dirData = ReadPayload(fs, rootLba, nSectors);

        return ParseDirRecords(dirData.AsSpan(0, Math.Clamp(rootSize, 0, dirData.Length)));
    }

    public static byte[] ReadIsoFile(string binFile, int lba, int size)
    {
        using var fs = File.OpenRead(binFile);
        var nSectors = (size + SectorData - 1) / SectorData;
        var payload = ReadPayload(fs, lba, nSectors);
        return payload[..Math.Clamp(size, 0, payload.Length)];
    }

    private static byte[] ReadPayload(FileStream fs, int lba, int nSectors)
    {
        var result = new byte[nSectors * SectorData];
        var sectorBuf = new byte[SectorRaw];

        for (var i = 0; i < nSectors; i++)
        {
            var pos = (long)(lba + i) * SectorRaw;
            if (pos >= fs.Length) break;
            fs.Position = pos;
            if (fs.ReadAtLeast(sectorBuf, SectorRaw, throwOnEndOfStream: false) < SectorRaw) break;

            sectorBuf.AsSpan(DataOffset, SectorData).CopyTo(result.AsSpan(i * SectorData));
        }
        return result;
    }

    private static OrderedDictionary<string, IsoDirEntry> ParseDirRecords(ReadOnlySpan<byte> buf)
    {
        var entries = new OrderedDictionary<string, IsoDirEntry>();
        var pos = 0;

        while (pos < buf.Length)
        {
            int recLen = buf[pos];
            if (recLen == 0)
            {
                // Records never straddle sectors: skip the padding
                var next = (pos / SectorData + 1) * SectorData;
                if (next >= buf.Length) break;
                pos = next;
                continue;
            }

            if (pos + recLen > buf.Length) break;

            var rec = buf.Slice(pos, recLen);
            pos += recLen;
            if (rec.Length < 33) continue;

            int nameLen = rec[32];
            if (33 + nameLen > rec.Length) continue;

            var nameBytes = rec.Slice(33, nameLen);
            var isSelfOrParent = nameLen == 1 && nameBytes[0] is 0x00 or 0x01;
            var isDir = (rec[25] & 0x02) != 0;
            if (isSelfOrParent || isDir) continue;

            // Drop the ";1" version suffix
            var filename = Encoding.UTF8.GetString(nameBytes).Split(';')[0];
            entries[filename] = new IsoDirEntry(filename, ReadInt32(rec, 2), ReadInt32(rec, 10));
        }

        return entries;
    }

    private static int ReadInt32(ReadOnlySpan<byte> bytes, int offset) =>
        BinaryPrimitives.ReadInt32LittleEndian(bytes[offset..]);
}

/// <summary>
/// Sega Saturn Patcher (.ssp) patch builder.
/// Compares two raw 2352-byte sector BIN tracks (original and modified)
/// and produces a .ssp (ZIP archive containing bsdiff patches per changed file).
/// </summary>
public sealed class SspBuilder
{
    private readonly string _originalBin;
    private readonly string _modifiedBin;
    private readonly string _outputFile;
    private readonly string _version;
    private readonly Action<string>? _onLog;
    private readonly Action<double>? _onProgress;

    public SspBuilder(
        string originalBin,
        string modifiedBin,
        string outputFile,
        string version = "1.0.0",
        Action<string>? onLog = null,
        Action<double>? onProgress = null)
    {
        _originalBin = originalBin;
        _modifiedBin = modifiedBin;
        _outputFile = outputFile;
        _version = version;
        _onLog = onLog;
        _onProgress = onProgress;
    }

    private void Log(string msg)
    {
        Logger.Log(msg);
        try
        {
            _onLog?.Invoke(msg);
        }
        catch
        {
            // A faulty listener must not abort the build
        }
    }

    private void UpdateProgress(double pct)
    {
        try
        {
            _onProgress?.Invoke(pct);
        }
        catch
        {
            // A faulty listener must not abort the build
        }
    }

    public void Build()
    {
        if (!File.Exists(_originalBin))
        {
            throw new FileNotFoundException($"Original BIN file not found: {_originalBin}", _originalBin);
        }
        if (!File.Exists(_modifiedBin))
        {
            throw new FileNotFoundException($"Modified BIN file not found: {_modifiedBin}", _modifiedBin);
        }

        Log("[SSP Builder] Scanning ISO9660 directory structures...");
        UpdateProgress(5.0);

        var origDirMap = Iso9660Reader.ReadRootDir(_originalBin);
        var modDirMap = Iso9660Reader.ReadRootDir(_modifiedBin);

        if (modDirMap.Count == 0)
        {
            throw new InvalidDataException("No files found in ISO9660 root directory.");
        }

        var md5Lines = new List<string>();
        var patches = new List<(string Name, byte[] Data)>();
        var bsdiff = new BsdiffEncoder();

        var index = 0;
        foreach (var (filename, modDirEntry) in modDirMap)
        {
            index++;
            UpdateProgress(5.0 + index / (double)modDirMap.Count * 85.0);

            if (!origDirMap.TryGetValue(filename, out var origDirEntry))
            {
                Log($"[SSP Builder WARN] File {filename} present in modified BIN but missing in original. Skipping.");
                continue;
            }

            var origBytes = Iso9660Reader.ReadIsoFile(_originalBin, origDirEntry.Lba, origDirEntry.Size);
            var modBytes = Iso9660Reader.ReadIsoFile(_modifiedBin, modDirEntry.Lba, modDirEntry.Size);

            if (origBytes.AsSpan().SequenceEqual(modBytes))
            {
                continue;
            }

            if (origBytes.Length != modBytes.Length)
            {
                throw new InvalidDataException(
                    $"File {filename} size mismatch (original {origBytes.Length} != modified {modBytes.Length}). " +
                    "SSP format only supports same-size file replacements.");
            }

            Log($"[SSP Builder] Encoding bsdiff diff for {filename} ({origBytes.Length} bytes)...");

            md5Lines.Add($"{filename}: {Convert.ToHexString(MD5.HashData(origBytes))}");
            patches.Add(($"{filename}._DFR", bsdiff.Encode(origBytes, modBytes)));
        }

        Log($"[SSP Builder] Packaging SSP archive with {patches.Count} patch entries...");
        UpdateProgress(92.0);

        Directory.CreateDirectory(PathUtil.DirName(_outputFile));
        if (File.Exists(_outputFile)) File.Delete(_outputFile);
        using (var archive = ZipFile.Open(_outputFile, ZipArchiveMode.Create))
        {
            foreach (var (name, data) in patches)
            {
                ZipUtil.AddEntry(archive, name, data);
            }
            ZipUtil.AddEntry(archive, "changes.md5", Encoding.UTF8.GetBytes($"{string.Join('\n', md5Lines)}\n"));
            ZipUtil.AddEntry(archive, "version.txt", Encoding.UTF8.GetBytes($"{_version}\n"));
        }

        UpdateProgress(100.0);
        Log($"[SSP Builder] Complete. Generated .ssp with {patches.Count} modified files.");
    }
}
