using System.IO.Compression;
using OpenRom.Core;
using OpenRom.Core.Patching;

namespace OpenRom.Core.Tests;

/// <summary>
/// Round trips through the real external tools. Each test only runs when its tool is present
/// in assets\windows (the tools are not part of the repository) and passes vacuously otherwise.
/// </summary>
public class BundledToolTests : TempDirTest
{
    private static bool Has(string tool) => File.Exists(AppConfig.GetToolPath(tool));

    private static byte[] RandomBytes(int seed, int length)
    {
        var data = new byte[length];
        new Random(seed).NextBytes(data);
        return data;
    }

    [Fact]
    public void XdeltaPatchRoundTrip()
    {
        if (!Has("xdelta3")) return;

        var original = RandomBytes(1, 200_000);
        var modified = (byte[])original.Clone();
        "PATCHED"u8.CopyTo(modified.AsSpan(50_000));
        Array.Resize(ref modified, 210_000);
        var origPath = WriteBytes(original, "original.bin");
        var modPath = WriteBytes(modified, "modified.bin");
        var patchPath = InTmp("patch.xdelta");

        var built = PatchBuilder.Build(origPath, modPath, patchPath, "xdelta");
        Assert.Equal("XDELTA", built.Format);
        Assert.True(built.OutputSizeBytes < 20_000, $"patch is {built.OutputSizeBytes} bytes");

        var report = RomPatcher.Apply(patchPath, origPath, InTmp("patched.bin"));
        Assert.Equal("xdelta", report.Format);
        Assert.Equal(modified, File.ReadAllBytes(InTmp("patched.bin")));

        // xdelta checks its source itself, even without the manifest
        File.Delete(patchPath + ".json");
        var wrong = WriteBytes(RandomBytes(2, 200_000), "wrong.bin");
        Assert.Throws<PatchException>(() => RomPatcher.Apply(patchPath, wrong, InTmp("out2.bin")));
    }

    [Fact]
    public void DcpWithXdeltaDiffsRoundTrip()
    {
        if (!Has("xdelta3")) return;

        var game = RandomBytes(3, 300_000);
        var patchedGame = (byte[])game.Clone();
        "TRANSLATED"u8.CopyTo(patchedGame.AsSpan(1000));

        WriteBytes(game, "orig", "1ST_READ.BIN");
        WriteText("unchanged", "orig", "DATA", "SAME.TXT");
        WriteBytes(patchedGame, "mod", "1ST_READ.BIN");
        WriteText("unchanged", "mod", "DATA", "SAME.TXT");
        WriteText("brand new", "mod", "DATA", "NEW.TXT");
        var dcp = InTmp("patch.dcp");

        new DcpBuilder(InTmp("orig"), InTmp("mod"), dcp).Build();
        using (var zip = ZipFile.OpenRead(dcp))
        {
            Assert.Equal(["DATA/NEW.TXT", "xdelta/1ST_READ.BIN.xdelta"], zip.Entries.Select(e => e.FullName));
        }
        Assert.True(new FileInfo(dcp).Length < 20_000);

        var result = new DcpPatcher().Apply(dcp, InTmp("orig"), InTmp("out"));
        Assert.True(result.Success, result.Error);
        Assert.Equal(1, result.XdeltaApplied);
        Assert.Equal(patchedGame, File.ReadAllBytes(InTmp("out", "1ST_READ.BIN")));
        Assert.Equal("brand new", File.ReadAllText(InTmp("out", "DATA", "NEW.TXT")));
        Assert.Equal(game, File.ReadAllBytes(InTmp("orig", "1ST_READ.BIN")));
    }

    [Fact]
    public void ChdRoundTripThroughChdman()
    {
        if (!Has("chdman")) return;

        var image = new byte[300 * 2352];
        for (var sector = 0; sector < 300; sector++)
        {
            var start = image.AsSpan(sector * 2352);
            start[1..11].Fill(0xFF);
            start[15] = 0x01;
            start.Slice(16, 2048).Fill((byte)sector);
        }
        WriteBytes(image, "disc.bin");
        var cue = WriteText("FILE \"disc.bin\" BINARY\n  TRACK 01 MODE1/2352\n    INDEX 01 00:00:00\n", "disc.cue");

        var toChd = new ConversionJob { FilePath = cue, OutputDir = InTmp("chd"), TargetFormat = "CHD", Verify = true, AudioCodec = "flac" };
        Directory.CreateDirectory(toChd.OutputDir);
        Assert.True(new Converter().Convert(toChd), toChd.Error);
        Assert.Equal("cd", Detector.DetectFile(InTmp("chd", "disc.chd")).ChdType);

        var back = new ConversionJob { FilePath = InTmp("chd", "disc.chd"), OutputDir = InTmp("back"), TargetFormat = "BIN/CUE" };
        Directory.CreateDirectory(back.OutputDir);
        Assert.True(new Converter().Convert(back), back.Error);
        Assert.Equal(image, File.ReadAllBytes(InTmp("back", "disc.bin")));
    }

    [Fact]
    public void EcmRoundTripKeepsLowerCaseExtension()
    {
        if (!Has("ecm") || !Has("unecm")) return;

        var image = new byte[100 * 2352];
        for (var sector = 0; sector < 100; sector++)
        {
            image.AsSpan(sector * 2352 + 1, 10).Fill(0xFF);
            image[sector * 2352 + 15] = 0x01;
        }
        var bin = WriteBytes(image, "disc.bin");

        var encode = new ConversionJob { FilePath = bin, OutputDir = InTmp("e"), TargetFormat = "ECM" };
        Directory.CreateDirectory(encode.OutputDir);
        Assert.True(new Converter().Convert(encode), encode.Error);

        var decode = new ConversionJob { FilePath = InTmp("e", "disc.ecm"), OutputDir = InTmp("d"), TargetFormat = "BIN" };
        Directory.CreateDirectory(decode.OutputDir);
        Assert.True(new Converter().Convert(decode), decode.Error);

        Assert.Equal(["disc.bin"], Directory.GetFiles(InTmp("d")).Select(Path.GetFileName));
        Assert.Equal(image, File.ReadAllBytes(InTmp("d", "disc.bin")));
    }
}
