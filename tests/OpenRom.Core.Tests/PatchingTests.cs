using System.IO.Compression;
using OpenRom.Core.Patching;

namespace OpenRom.Core.Tests;

public class PatchingTests : TempDirTest
{
    private static byte[] RandomBytes(int seed, int length)
    {
        var data = new byte[length];
        new Random(seed).NextBytes(data);
        return data;
    }

    /// <summary>Scattered single-byte edits, a rewritten block and a long run of one value.</summary>
    private static byte[] Edit(byte[] original, int? newLength = null)
    {
        var modified = (byte[])original.Clone();
        var rng = new Random(99);
        for (var i = 0; i < 30; i++) modified[rng.Next(modified.Length)] ^= 0x5A;
        "PATCHED BY OPENROM"u8.CopyTo(modified.AsSpan(4000));
        modified.AsSpan(9000, 300).Fill(0xEE);

        if (newLength is { } length)
        {
            var oldLength = modified.Length;
            Array.Resize(ref modified, length);
            for (var i = oldLength; i < length; i++) modified[i] = (byte)(i * 31);
        }
        return modified;
    }

    private (string Original, string Modified) WriteRoms(byte[] original, byte[] modified, string ext = "bin") =>
        (WriteBytes(original, $"original.{ext}"), WriteBytes(modified, $"modified.{ext}"));

    private byte[] BuildAndApply(string format, byte[] original, byte[] modified, bool expectManifest = true)
    {
        var (origPath, modPath) = WriteRoms(original, modified);
        var patchPath = InTmp($"patch{PatchBuilder.ExtensionFor(format)}");
        var outPath = InTmp("patched.bin");

        var built = PatchBuilder.Build(origPath, modPath, patchPath, format);
        Assert.Equal(format.ToUpperInvariant(), built.Format);
        Assert.Equal(new FileInfo(patchPath).Length, built.OutputSizeBytes);
        Assert.Equal(expectManifest, File.Exists(patchPath + ".json"));

        var report = RomPatcher.Apply(patchPath, origPath, outPath);
        if (expectManifest)
        {
            Assert.Equal(new PatchCheck("Base ROM (SHA-256 manifest)", CheckOutcome.Passed), report.Checks[0]);
        }
        return File.ReadAllBytes(outPath);
    }

    [Theory]
    [InlineData("IPS")]
    [InlineData("IPS32")]
    [InlineData("BPS")]
    [InlineData("UPS")]
    [InlineData("EBP")]
    [InlineData("PPF3")]
    [InlineData("APS (GBA)")]
    [InlineData("APS (N64)")]
    public void RoundTripSameSize(string format)
    {
        var original = RandomBytes(1, 70_000);
        var modified = Edit(original);

        Assert.Equal(modified, BuildAndApply(format, original, modified));
    }

    [Theory]
    [InlineData("IPS")]
    [InlineData("IPS32")]
    [InlineData("BPS")]
    [InlineData("UPS")]
    [InlineData("EBP")]
    [InlineData("PPF3")]
    [InlineData("APS (GBA)")]
    [InlineData("APS (N64)")]
    public void RoundTripGrownRom(string format)
    {
        var original = RandomBytes(2, 70_000);
        var modified = Edit(original, newLength: 140_000);

        Assert.Equal(modified, BuildAndApply(format, original, modified));
    }

    [Theory]
    [InlineData("IPS")]
    [InlineData("IPS32")]
    [InlineData("BPS")]
    [InlineData("UPS")]
    [InlineData("APS (GBA)")]
    [InlineData("APS (N64)")]
    public void RoundTripShrunkRom(string format)
    {
        var original = RandomBytes(3, 140_000);
        var modified = Edit(original, newLength: 70_000);

        Assert.Equal(modified, BuildAndApply(format, original, modified));
    }

    [Theory]
    [InlineData("IPS")]
    [InlineData("BPS")]
    [InlineData("UPS")]
    [InlineData("PPF3")]
    public void IdenticalRomsGiveNoOpPatch(string format)
    {
        var rom = RandomBytes(4, 5000);
        Assert.Equal(rom, BuildAndApply(format, rom, (byte[])rom.Clone()));
    }

    [Fact]
    public void IpsAppliesHandWrittenPatchWithRleAndExtension()
    {
        var rom = WriteBytes(Enumerable.Repeat((byte)0x11, 16).ToArray(), "rom.bin");
        byte[] patch =
        [
            .. "PATCH"u8,
            0x00, 0x00, 0x02, 0x00, 0x02, 0xAA, 0xBB, // 2 bytes at offset 2
            0x00, 0x00, 0x14, 0x00, 0x00, 0x00, 0x04, 0xFF, // RLE: 4 x 0xFF at offset 20 (past the end)
            0x00, 0x00, 0x00, 0x00, 0x01, 0xCC, // out-of-order record at offset 0
            .. "EOF"u8,
        ];
        var output = InTmp("out.bin");

        var report = RomPatcher.Apply(WriteBytes(patch, "hand.ips"), rom, output);

        Assert.Equal("IPS", report.Format);
        Assert.Empty(report.Checks);
        Assert.Equal(
            new byte[]
            {
                0xCC, 0x11, 0xAA, 0xBB, 0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x11,
                0x00, 0x00, 0x00, 0x00, 0xFF, 0xFF, 0xFF, 0xFF,
            },
            File.ReadAllBytes(output));
    }

    [Fact]
    public void IpsTruncationExtensionShrinksOutput()
    {
        var rom = WriteBytes(Enumerable.Repeat((byte)0x11, 16).ToArray(), "rom.bin");
        byte[] patch = [.. "PATCH"u8, 0x00, 0x00, 0x01, 0x00, 0x01, 0x77, .. "EOF"u8, 0x00, 0x00, 0x08];
        var output = InTmp("out.bin");

        RomPatcher.Apply(WriteBytes(patch, "cut.ips"), rom, output);

        Assert.Equal(new byte[] { 0x11, 0x77, 0x11, 0x11, 0x11, 0x11, 0x11, 0x11 }, File.ReadAllBytes(output));
    }

    [Fact]
    public void BpsAppliesHandWrittenPatchWithAllActions()
    {
        // Reference vector built by hand from the beat specification:
        // source "ABCDEFGH" -> target "ABxyEFGHHHHABC"
        byte[] source = [.. "ABCDEFGH"u8];
        byte[] target = [.. "ABxyEFGHHHHABC"u8];

        using var body = new MemoryStream();
        body.Write("BPS1"u8);
        body.WriteByte(0x80 | 8); // source size
        body.WriteByte(0x80 | 14); // target size
        body.WriteByte(0x80); // metadata size 0
        body.WriteByte(0x80 | ((2 - 1) << 2) | 0); // SOURCE_READ 2: "AB"
        body.WriteByte(0x80 | ((2 - 1) << 2) | 1); // TARGET_READ 2: "xy"
        body.Write("xy"u8);
        body.WriteByte(0x80 | ((4 - 1) << 2) | 0); // SOURCE_READ 4: "EFGH"
        body.WriteByte(0x80 | ((3 - 1) << 2) | 3); // TARGET_COPY 3 from offset +7: "HHH" (overlapping)
        body.WriteByte(0x80 | (7 << 1));
        body.WriteByte(0x80 | ((3 - 1) << 2) | 2); // SOURCE_COPY 3 from offset +0: "ABC"
        body.WriteByte(0x80 | (0 << 1));

        void Crc(uint value) => body.Write(BitConverter.GetBytes(value));
        Crc(Checksums.Crc32(source));
        Crc(Checksums.Crc32(target));
        Crc(Checksums.Crc32(body.ToArray()));

        var output = InTmp("out.bin");
        var report = RomPatcher.Apply(WriteBytes(body.ToArray(), "hand.bps"), WriteBytes(source, "src.bin"), output);

        Assert.Equal(target, File.ReadAllBytes(output));
        Assert.Equal(3, report.Checks.Count);
        Assert.All(report.Checks, c => Assert.Equal(CheckOutcome.Passed, c.Outcome));
    }

    [Theory]
    [InlineData("BPS")]
    [InlineData("UPS")]
    public void ChecksummedFormatsRejectWrongRomUnlessIgnored(string format)
    {
        var original = RandomBytes(5, 20_000);
        var (origPath, modPath) = WriteRoms(original, Edit(original));
        var patchPath = InTmp($"patch{PatchBuilder.ExtensionFor(format)}");
        PatchBuilder.Build(origPath, modPath, patchPath, format);
        File.Delete(patchPath + ".json"); // exercise the format's own checksum, not the manifest

        var wrongRom = WriteBytes(RandomBytes(6, 20_000), "wrong.bin");
        var e = Assert.Throws<PatchException>(() => RomPatcher.Apply(patchPath, wrongRom, InTmp("out.bin")));
        Assert.Equal("ROM is not compatible with this patch.", e.Message);

        var report = RomPatcher.Apply(patchPath, wrongRom, InTmp("forced.bin"), ignoreChecksum: true);
        Assert.All(report.Checks, c => Assert.Equal(CheckOutcome.Skipped, c.Outcome));
    }

    [Fact]
    public void CorruptedPatchIsDetectedByItsOwnChecksum()
    {
        var original = RandomBytes(7, 20_000);
        var (origPath, modPath) = WriteRoms(original, Edit(original));
        var patchPath = InTmp("patch.bps");
        PatchBuilder.Build(origPath, modPath, patchPath, "BPS");

        var bytes = File.ReadAllBytes(patchPath);
        bytes[bytes.Length / 2] ^= 0xFF;
        File.WriteAllBytes(patchPath, bytes);

        var e = Assert.Throws<PatchException>(() => RomPatcher.Apply(patchPath, origPath, InTmp("out.bin")));
        Assert.Equal("Patch file is corrupted (CRC mismatch).", e.Message);
    }

    [Fact]
    public void ManifestProtectsChecksumlessFormats()
    {
        var original = RandomBytes(8, 20_000);
        var (origPath, modPath) = WriteRoms(original, Edit(original));
        var patchPath = InTmp("patch.ips");
        var built = PatchBuilder.Build(origPath, modPath, patchPath, "IPS");

        Assert.Equal(patchPath + ".json", built.ManifestPath);
        var manifest = PatchManifest.ReadForPatch(patchPath)!;
        Assert.Equal("IPS", manifest.Format);
        Assert.Equal(20_000, manifest.BaseRom.SizeBytes);
        Assert.Equal("original.bin", manifest.BaseRom.FileName);
        Assert.Equal(64, manifest.TargetRom.Sha256.Length);

        var wrongRom = WriteBytes(RandomBytes(9, 20_000), "wrong.bin");
        var e = Assert.Throws<PatchException>(() => RomPatcher.Apply(patchPath, wrongRom, InTmp("out.bin")));
        Assert.StartsWith("Base ROM mismatch.", e.Message);
        Assert.False(File.Exists(InTmp("out.bin")));

        // IPS itself has no checksum: without the manifest check the patch goes through
        RomPatcher.Apply(patchPath, wrongRom, InTmp("forced.bin"), ignoreChecksum: true);
        Assert.True(File.Exists(InTmp("forced.bin")));
    }

    [Theory]
    [InlineData("UPS")]
    [InlineData("APS (GBA)")]
    public void SymmetricFormatsAlsoRevertThePatchedRom(string format)
    {
        var original = RandomBytes(10, 70_000);
        var modified = Edit(original, newLength: 100_000);
        var (origPath, modPath) = WriteRoms(original, modified);
        var patchPath = InTmp($"patch{PatchBuilder.ExtensionFor(format)}");
        PatchBuilder.Build(origPath, modPath, patchPath, format);
        File.Delete(patchPath + ".json"); // the manifest only knows the forward direction

        RomPatcher.Apply(patchPath, modPath, InTmp("reverted.bin"));

        Assert.Equal(original, File.ReadAllBytes(InTmp("reverted.bin")));
    }

    [Fact]
    public void ApsN64EmbedsAndVerifiesCartridgeHeader()
    {
        var original = RandomBytes(11, 16_384);
        original[0] = 0x80; // big-endian .z64 image
        var modified = (byte[])original.Clone();
        modified.AsSpan(0x1000, 64).Fill(0x42);
        modified[0x2000] ^= 0x01;

        var (origPath, modPath) = WriteRoms(original, modified, "z64");
        var patchPath = InTmp("patch.aps");
        PatchBuilder.Build(origPath, modPath, patchPath, "APS (N64)");
        File.Delete(patchPath + ".json"); // exercise the format's own check, not the manifest

        var report = RomPatcher.Apply(patchPath, origPath, InTmp("out.z64"));
        Assert.Equal([new PatchCheck("ROM header", CheckOutcome.Passed)], report.Checks);
        Assert.Equal(modified, File.ReadAllBytes(InTmp("out.z64")));

        // Same size, different cartridge id: refused
        var other = (byte[])original.Clone();
        other[0x3c] ^= 0xFF;
        var e = Assert.Throws<PatchException>(
            () => RomPatcher.Apply(patchPath, WriteBytes(other, "other.z64"), InTmp("out2.z64")));
        Assert.Equal("ROM is not compatible with this patch.", e.Message);
    }

    [Fact]
    public void PpfBuilderWritesStandardVersion3Header()
    {
        var original = RandomBytes(12, 4096);
        var modified = (byte[])original.Clone();
        modified[100] ^= 0xFF;
        var (origPath, modPath) = WriteRoms(original, modified);
        var patchPath = InTmp("patch.ppf");
        PatchBuilder.Build(origPath, modPath, patchPath, "PPF3");

        var patch = File.ReadAllBytes(patchPath);
        Assert.Equal("PPF30"u8.ToArray(), patch[..5]);
        Assert.Equal(0x02, patch[5]);
        Assert.Equal("Created with OpenROM", System.Text.Encoding.ASCII.GetString(patch, 6, 50).TrimEnd());
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, patch[56..60]);
        // One record: 8-byte offset, 1-byte length, data
        Assert.Equal(60 + 8 + 1 + 1, patch.Length);
        Assert.Equal(100, BitConverter.ToInt64(patch, 60));
        Assert.Equal(modified[100], patch[69]);
    }

    [Fact]
    public void Crc16MatchesCcittFalseCheckValue() =>
        Assert.Equal(0x29B1, Checksums.Crc16("123456789"u8));

    [Fact]
    public void RejectsInvalidAndUnknownPatches()
    {
        var rom = WriteBytes(RandomBytes(13, 1000), "rom.bin");
        var junk = RandomBytes(14, 400);

        Assert.Equal(
            "Not a valid IPS patch.",
            Assert.Throws<PatchException>(() => RomPatcher.Apply(WriteBytes(junk, "x.ips"), rom, InTmp("o1"))).Message);
        Assert.Equal(
            "Not a valid BPS patch.",
            Assert.Throws<PatchException>(() => RomPatcher.Apply(WriteBytes(junk, "x.bps"), rom, InTmp("o2"))).Message);
        Assert.Equal(
            "Not a valid PPF patch.",
            Assert.Throws<PatchException>(() => RomPatcher.Apply(WriteBytes(junk, "x.ppf"), rom, InTmp("o3"))).Message);
        Assert.Equal(
            "Unknown patch format: .zzz",
            Assert.Throws<PatchException>(() => RomPatcher.Apply(WriteBytes(junk, "x.zzz"), rom, InTmp("o4"))).Message);
        Assert.Contains(
            "must be different",
            Assert.Throws<PatchException>(() => RomPatcher.Apply(WriteBytes(junk, "y.ips"), rom, rom)).Message);
    }

    [Fact]
    public void TruncatedBpsReportsCorruptionInsteadOfCrashing()
    {
        // Source size 8, target size 16, no metadata, then SOURCE_READ of 9 bytes from an 8-byte ROM
        byte[] patch = [.. "BPS1"u8, 0x88, 0x90, 0x80, 0xA0, .. new byte[12]];
        var rom = WriteBytes(new byte[8], "rom.bin");

        var e = Assert.Throws<PatchException>(
            () => RomPatcher.Apply(WriteBytes(patch, "bad.bps"), rom, InTmp("out.bin"), ignoreChecksum: true));
        Assert.Contains("corrupted", e.Message);
    }

    [Theory]
    [InlineData("game.ips", "IPS", true)]
    [InlineData("game.XDELTA", "xdelta", true)]
    [InlineData("disc.ssp", "SSP (Saturn)", true)]
    [InlineData("disc.dcp", "DCP (Dreamcast)", true)]
    [InlineData("game.iso", null, false)]
    public void FormatDetectionByExtension(string file, string? name, bool supported)
    {
        Assert.Equal(name, RomPatcher.FormatName(file));
        Assert.Equal(supported, RomPatcher.IsSupportedPatch(file));
    }

    [Fact]
    public void XdeltaWithoutToolExplainsWhatIsMissing()
    {
        AppConfig.SaveConfig(new Dictionary<string, string> { ["xdelta3"] = InTmp("missing_xdelta3.exe") });
        var (origPath, modPath) = WriteRoms(RandomBytes(15, 1000), RandomBytes(16, 1000));

        var e = Assert.Throws<PatchException>(() => PatchBuilder.Build(origPath, modPath, InTmp("p.xdelta"), "xdelta"));
        Assert.StartsWith("xdelta3 binary not found", e.Message);
    }

    [Fact]
    public void DcpFormatBuildsFromFolders()
    {
        WriteText("ORIGINAL", "orig", "1ST_READ.BIN");
        WriteText("MODIFIED", "mod", "1ST_READ.BIN");
        AppConfig.SaveConfig(new Dictionary<string, string> { ["xdelta3"] = InTmp("missing_xdelta3.exe") });

        var report = PatchBuilder.Build(InTmp("orig"), InTmp("mod"), InTmp("patch.dcp"), "DCP");

        Assert.Equal("DCP", report.Format);
        Assert.Null(report.ManifestPath);
        using var zip = ZipFile.OpenRead(InTmp("patch.dcp"));
        Assert.Equal(["1ST_READ.BIN"], zip.Entries.Select(e => e.FullName));
    }
}
