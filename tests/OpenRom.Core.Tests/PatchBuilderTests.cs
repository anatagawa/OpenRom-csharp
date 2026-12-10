using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using ICSharpCode.SharpZipLib.BZip2;
using OpenRom.Core;

namespace OpenRom.Core.Tests;

public class PatchBuilderTests : TempDirTest
{
    // ---- DCP (Dreamcast) ----

    private (string Orig, string Mod) CreateDiscTrees()
    {
        WriteText("ORIGINAL_BOOTSECTOR_IPBIN_HEADER_12345", "orig", "bootsector", "IP.BIN");
        WriteText("ORIGINAL_GAME_CODE_ABCDEF", "orig", "1ST_READ.BIN");
        WriteText("SAME_CONFIG_DATA", "orig", "DATA", "CONFIG.TXT");

        WriteText("MODIFIED_BOOTSECTOR_IPBIN_HEADER_67890", "mod", "bootsector", "IP.BIN");
        WriteText("MODIFIED_GAME_CODE_XYZ123", "mod", "1ST_READ.BIN");
        WriteText("SAME_CONFIG_DATA", "mod", "DATA", "CONFIG.TXT");
        WriteText("NEW_FILE_ADDED_VERBATIM", "mod", "DATA", "NEWFILE.BIN");

        return (InTmp("orig"), InTmp("mod"));
    }

    [Fact]
    public void DcpBuilderCreatesArchiveWithVerbatimEntries()
    {
        var (orig, mod) = CreateDiscTrees();
        var dcp = InTmp("test_patch.dcp");

        new DcpBuilder(orig, mod, dcp, useXdelta: false).Build();

        using var archive = ZipFile.OpenRead(dcp);
        Assert.Equal(
            ["1ST_READ.BIN", "DATA/NEWFILE.BIN", "bootsector/IP.BIN"],
            archive.Entries.Select(e => e.FullName));
    }

    [Fact]
    public void DcpBuilderAndPatcherRoundTrip()
    {
        var (orig, mod) = CreateDiscTrees();
        var dcp = InTmp("test_patch.dcp");
        new DcpBuilder(orig, mod, dcp, useXdelta: false).Build();

        var progress = new List<double>();
        var result = new DcpPatcher(onProgress: progress.Add).Apply(dcp, orig, InTmp("output"));

        Assert.True(result.Success, result.Error);
        Assert.Equal(2, result.FilesPatched);
        Assert.True(result.IpBinReplaced);
        Assert.Equal(100.0, progress[^1]);

        Assert.Equal("MODIFIED_BOOTSECTOR_IPBIN_HEADER_67890", File.ReadAllText(InTmp("output", "IP.BIN")));
        Assert.Equal("MODIFIED_GAME_CODE_XYZ123", File.ReadAllText(InTmp("output", "1ST_READ.BIN")));
        Assert.Equal("SAME_CONFIG_DATA", File.ReadAllText(InTmp("output", "DATA", "CONFIG.TXT")));
        Assert.Equal("NEW_FILE_ADDED_VERBATIM", File.ReadAllText(InTmp("output", "DATA", "NEWFILE.BIN")));

        // The source disc is left alone and no staging directory survives
        Assert.Equal("ORIGINAL_GAME_CODE_ABCDEF", File.ReadAllText(InTmp("orig", "1ST_READ.BIN")));
        Assert.DoesNotContain(Directory.GetDirectories(TmpDir), d => d.Contains("openrom-staging"));
    }

    [Fact]
    public void DcpPatcherRejectsZipSlip()
    {
        WriteText("dummy track data", "disc", "track01.bin");
        var dcp = InTmp("malicious.dcp");
        using (var zip = ZipFile.Open(dcp, ZipArchiveMode.Create))
        {
            using var s = zip.CreateEntry("../evil.txt").Open();
            s.Write("malicious payload"u8);
        }

        var res = new DcpPatcher().Apply(dcp, InTmp("disc"), InTmp("output"));

        Assert.False(res.Success);
        Assert.Contains("Malicious archive entry detected", res.Error);
        Assert.False(File.Exists(InTmp("evil.txt")));
        Assert.False(Directory.Exists(InTmp("output")));
    }

    [Fact]
    public void DcpPatcherRejectsOutputInsideSourceDisc()
    {
        Directory.CreateDirectory(InTmp("disc"));
        var dcp = InTmp("empty.dcp");
        ZipFile.Open(dcp, ZipArchiveMode.Create).Dispose();

        var result = new DcpPatcher().Apply(dcp, InTmp("disc"), InTmp("disc", "patched"));

        Assert.False(result.Success);
        Assert.Contains("outside the source disc", result.Error);
        Assert.False(Directory.Exists(InTmp("disc", "patched")));
    }

    // ---- EDC / ECC ----

    private static void StampSectorHeader(Span<byte> sector, int lba)
    {
        sector[0] = 0x00;
        sector[1..11].Fill(0xFF);
        sector[11] = 0x00;
        sector[12] = (byte)(lba / (60 * 75));
        sector[13] = (byte)(lba / 75 % 60 + 2); // +2 sec offset standard
        sector[14] = (byte)(lba % 75);
        sector[15] = 0x01; // Mode 1
    }

    [Fact]
    public void EdcMatchesCdRomReferenceChecksum()
    {
        // CD-ROM EDC is CRC-32 with the reflected polynomial 0xD8018001, zero init, no final XOR
        static uint Reference(ReadOnlySpan<byte> data)
        {
            uint crc = 0;
            foreach (var b in data)
            {
                crc ^= b;
                for (var i = 0; i < 8; i++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xD8018001 : crc >> 1;
            }
            return crc;
        }

        var data = Enumerable.Range(0, 2064).Select(i => (byte)i).ToArray();
        Assert.Equal(Reference(data), new EccEdc().GenerateEdc(data));
        Assert.NotEqual(0u, new EccEdc().GenerateEdc(data));
    }

    [Fact]
    public void RecalculateSectorProducesConsistentEdcAndEcc()
    {
        var ecc = new EccEdc();
        var sector = new byte[2352];
        StampSectorHeader(sector, 16);
        for (var i = 0x10; i < 0x810; i++) sector[i] = (byte)(i ^ 0x5A);

        ecc.RecalculateSector(sector);

        Assert.Equal(ecc.GenerateEdc(sector.AsSpan(0, 0x810)), BinaryPrimitives.ReadUInt32LittleEndian(sector.AsSpan(0x810)));
        Assert.All(sector[0x814..0x81C], b => Assert.Equal(0, b));
        Assert.Contains(sector[0x81C..0x8C8], b => b != 0);
        Assert.Contains(sector[0x8C8..0x930], b => b != 0);

        // Reed-Solomon property: every P and Q codeword XORs to zero once its parity is included.
        // P codeword n = bytes 12 + n + 86*k (k = 0..25), Q codeword n follows the diagonal.
        for (var n = 0; n < 86; n++)
        {
            byte xor = 0;
            for (var k = 0; k < 26; k++) xor ^= sector[12 + n + 86 * k];
            Assert.Equal(0, xor);
        }
        for (var n = 0; n < 52; n++)
        {
            byte xor = 0;
            for (var k = 0; k < 43; k++) xor ^= sector[12 + (n / 2 * 86 + (n & 1) + 88 * k) % 2236];
            xor ^= sector[12 + 2236 + n];
            xor ^= sector[12 + 2236 + 52 + n];
            Assert.Equal(0, xor);
        }

        // Idempotent on an already valid sector
        var again = (byte[])sector.Clone();
        ecc.RecalculateSector(again);
        Assert.Equal(sector, again);
    }

    // ---- bsdiff ----

    private static int[] NaiveSuffixArray(byte[] data) =>
        Enumerable.Range(0, data.Length)
            .OrderBy(i => i, Comparer<int>.Create((a, b) => data.AsSpan(a).SequenceCompareTo(data.AsSpan(b))))
            .ToArray();

    [Theory]
    [InlineData("")]
    [InlineData("a")]
    [InlineData("banana")]
    [InlineData("aaaaaaaaaaaaaaaa")]
    [InlineData("abababababababab")]
    [InlineData("mississippi$mississippi")]
    public void SuffixArrayMatchesNaiveSort(string text)
    {
        var data = Encoding.ASCII.GetBytes(text);
        Assert.Equal(NaiveSuffixArray(data), BsdiffEncoder.BuildSuffixArray(data));
    }

    [Fact]
    public void SuffixArrayMatchesNaiveSortOnRandomData()
    {
        var rng = new Random(1234);
        foreach (var alphabet in new[] { 2, 4, 256 })
        {
            var data = new byte[3000];
            for (var i = 0; i < data.Length; i++) data[i] = (byte)rng.Next(alphabet);
            Assert.Equal(NaiveSuffixArray(data), BsdiffEncoder.BuildSuffixArray(data));
        }
    }

    private static long ReadOffT(ReadOnlySpan<byte> buf)
    {
        var magnitude = BinaryPrimitives.ReadInt64LittleEndian(buf) & long.MaxValue;
        return (buf[7] & 0x80) != 0 ? -magnitude : magnitude;
    }

    private static byte[] BUnzip(byte[] data, int offset, int length)
    {
        using var bz = new BZip2InputStream(new MemoryStream(data, offset, length));
        using var output = new MemoryStream();
        bz.CopyTo(output);
        return output.ToArray();
    }

    /// <summary>Reference bspatch (Colin Percival's BSDIFF40 format).</summary>
    private static byte[] BsPatch(byte[] oldData, byte[] patch)
    {
        Assert.Equal("BSDIFF40", Encoding.ASCII.GetString(patch, 0, 8));
        var ctrlLen = (int)ReadOffT(patch.AsSpan(8));
        var diffLen = (int)ReadOffT(patch.AsSpan(16));
        var newSize = (int)ReadOffT(patch.AsSpan(24));

        var ctrl = BUnzip(patch, 32, ctrlLen);
        var diff = BUnzip(patch, 32 + ctrlLen, diffLen);
        var extra = BUnzip(patch, 32 + ctrlLen + diffLen, patch.Length - 32 - ctrlLen - diffLen);

        var result = new byte[newSize];
        int newPos = 0, oldPos = 0, diffPos = 0, extraPos = 0;
        for (var c = 0; c < ctrl.Length; c += 24)
        {
            var x = (int)ReadOffT(ctrl.AsSpan(c));
            var y = (int)ReadOffT(ctrl.AsSpan(c + 8));
            var z = (int)ReadOffT(ctrl.AsSpan(c + 16));

            for (var i = 0; i < x; i++)
            {
                var o = oldPos + i >= 0 && oldPos + i < oldData.Length ? oldData[oldPos + i] : (byte)0;
                result[newPos + i] = (byte)(diff[diffPos + i] + o);
            }
            newPos += x;
            oldPos += x;
            diffPos += x;

            extra.AsSpan(extraPos, y).CopyTo(result.AsSpan(newPos));
            newPos += y;
            extraPos += y;
            oldPos += z;
        }

        Assert.Equal(newSize, newPos);
        return result;
    }

    [Fact]
    public void BsdiffPatchesApplyWithReferenceDecoder()
    {
        var rng = new Random(42);
        var oldData = new byte[20000];
        rng.NextBytes(oldData);
        Array.Clear(oldData, 5000, 3000); // a long run, the worst case for suffix sorting

        // Same size, scattered edits (the SSP case)
        var edited = (byte[])oldData.Clone();
        for (var i = 0; i < 40; i++) edited[rng.Next(edited.Length)] ^= 0x55;
        Encoding.ASCII.GetBytes("PATCHED TEXT").CopyTo(edited, 6000);

        // Insertion + deletion + appended data
        var reshaped = oldData[..4000].Concat(Encoding.ASCII.GetBytes("inserted block")).Concat(oldData[9000..])
            .Concat(new byte[500].Select((_, i) => (byte)(i * 7))).ToArray();

        var encoder = new BsdiffEncoder();
        foreach (var newData in new byte[][] { edited, reshaped, oldData, [], Encoding.ASCII.GetBytes("unrelated") })
        {
            var patch = encoder.Encode(oldData, newData);
            Assert.Equal(newData, BsPatch(oldData, patch));
        }

        // A patch of mostly identical data must be far smaller than the data itself
        Assert.True(encoder.Encode(oldData, edited).Length < 2000);
        Assert.Equal(Encoding.ASCII.GetBytes("from nothing"), BsPatch([], encoder.Encode([], Encoding.ASCII.GetBytes("from nothing"))));
    }

    // ---- SSP (Saturn) ----

    private string CreateMockIsoBin(string name, string filename, byte[] fileContent)
    {
        const int totalSectors = 32;
        var bin = new byte[totalSectors * 2352];
        Span<byte> Payload(int lba) => bin.AsSpan(lba * 2352 + 0x10, 2048);

        // Sector 16: Primary Volume Descriptor, root directory record at offset 156
        var pvd = Payload(16);
        pvd[0] = 0x01;
        "CD001"u8.CopyTo(pvd[1..]);
        pvd[156] = 34;
        BinaryPrimitives.WriteInt32LittleEndian(pvd[(156 + 2)..], 17);
        BinaryPrimitives.WriteInt32LittleEndian(pvd[(156 + 10)..], 2048);

        // Sector 17: root directory with ".", ".." and the target file
        var dir = Payload(17);
        for (var i = 0; i < 2; i++)
        {
            var rec = dir[(i * 34)..];
            rec[0] = 34;
            BinaryPrimitives.WriteInt32LittleEndian(rec[2..], 17);
            BinaryPrimitives.WriteInt32LittleEndian(rec[10..], 2048);
            rec[25] = 0x02;
            rec[32] = 1;
            rec[33] = (byte)i;
        }

        var isoName = Encoding.ASCII.GetBytes($"{filename};1");
        var fileRec = dir[68..];
        fileRec[0] = (byte)((33 + isoName.Length + 1) & ~1);
        BinaryPrimitives.WriteInt32LittleEndian(fileRec[2..], 18);
        BinaryPrimitives.WriteInt32LittleEndian(fileRec[10..], fileContent.Length);
        fileRec[32] = (byte)isoName.Length;
        isoName.CopyTo(fileRec[33..]);

        // Sector 18: file data
        fileContent.CopyTo(Payload(18));

        var ecc = new EccEdc();
        for (var s = 0; s < totalSectors; s++)
        {
            var sector = bin.AsSpan(s * 2352, 2352);
            StampSectorHeader(sector, s);
            ecc.RecalculateSector(sector);
        }

        return WriteBytes(bin, name);
    }

    [Fact]
    public void Iso9660ReaderListsRootFilesFromRawBin()
    {
        var content = Encoding.ASCII.GetBytes("ORIGINAL SATURN FILE CONTENT 1234567890");
        var bin = CreateMockIsoBin("orig.bin", "TEST.BIN", content);

        var root = Iso9660Reader.ReadRootDir(bin);
        var entry = Assert.Single(root).Value;
        Assert.Equal(new IsoDirEntry("TEST.BIN", 18, content.Length), entry);
        Assert.Equal(content, Iso9660Reader.ReadIsoFile(bin, entry.Lba, entry.Size));

        Assert.Throws<InvalidDataException>(() => Iso9660Reader.ReadRootDir(WriteBytes(new byte[32 * 2352], "blank.bin")));
    }

    [Fact]
    public void SspBuilderGeneratesArchiveWithApplicablePatch()
    {
        var origContent = Encoding.ASCII.GetBytes("ORIGINAL SATURN FILE CONTENT 1234567890");
        var modContent = Encoding.ASCII.GetBytes("MODIFIED SATURN FILE CONTENT 1234567890");
        var origBin = CreateMockIsoBin("orig.bin", "TEST.BIN", origContent);
        var modBin = CreateMockIsoBin("mod.bin", "TEST.BIN", modContent);
        var ssp = InTmp("out", "patch.ssp");

        new SspBuilder(origBin, modBin, ssp, version: "1.2.3").Build();

        using var archive = ZipFile.OpenRead(ssp);
        Assert.Equal(["TEST.BIN._DFR", "changes.md5", "version.txt"], archive.Entries.Select(e => e.FullName));

        string ReadEntry(string name)
        {
            using var reader = new StreamReader(archive.GetEntry(name)!.Open(), Encoding.UTF8);
            return reader.ReadToEnd();
        }

        Assert.Equal($"TEST.BIN: {Convert.ToHexString(MD5.HashData(origContent))}\n", ReadEntry("changes.md5"));
        Assert.Equal("1.2.3\n", ReadEntry("version.txt"));

        using var patchStream = new MemoryStream();
        using (var entryStream = archive.GetEntry("TEST.BIN._DFR")!.Open()) entryStream.CopyTo(patchStream);
        Assert.Equal(modContent, BsPatch(origContent, patchStream.ToArray()));
    }

    [Fact]
    public void SspPatchAppliesWithSaturnPatcherWhenPresent()
    {
        // The tool is not part of the repository: without it there is nothing to check
        if (!File.Exists(AppConfig.GetToolPath("saturn-patcher"))) return;

        var origContent = Encoding.ASCII.GetBytes("ORIGINAL SATURN FILE CONTENT 1234567890");
        var modContent = Encoding.ASCII.GetBytes("MODIFIED SATURN FILE CONTENT 1234567890");
        var origBin = CreateMockIsoBin("orig.bin", "TEST.BIN", origContent);
        var modBin = CreateMockIsoBin("mod.bin", "TEST.BIN", modContent);
        var ssp = InTmp("patch.ssp");
        new SspBuilder(origBin, modBin, ssp).Build();

        var target = InTmp("target.bin");
        File.Copy(origBin, target);
        OpenRom.Core.Patching.RomPatcher.ApplySsp(ssp, target);

        Assert.Equal(modContent, Iso9660Reader.ReadIsoFile(target, 18, modContent.Length));
        Assert.Equal(File.ReadAllBytes(modBin), File.ReadAllBytes(target));
    }

    [Fact]
    public void SspBuilderRejectsResizedFiles()
    {
        var origBin = CreateMockIsoBin("orig.bin", "TEST.BIN", Encoding.ASCII.GetBytes("SHORT"));
        var modBin = CreateMockIsoBin("mod.bin", "TEST.BIN", Encoding.ASCII.GetBytes("MUCH LONGER CONTENT"));

        var e = Assert.Throws<InvalidDataException>(() => new SspBuilder(origBin, modBin, InTmp("patch.ssp")).Build());
        Assert.Contains("size mismatch", e.Message);
    }
}
