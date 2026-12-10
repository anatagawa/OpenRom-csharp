using System.Text;
using OpenRom.Core;

namespace OpenRom.Core.Tests;

public class DetectorTests : TempDirTest
{
    [Fact]
    public void WuaFileDetectionAndTargets()
    {
        var wuaPath = WriteBytes(new byte[100], "game.wua");

        var info = Detector.DetectFile(wuaPath);
        Assert.Equal("WUA", info.Format);
        Assert.Equal("Wii U (ZArchive)", info.Platform);
        Assert.Equal(["ISO", "WUD"], info.ValidTargets);

        Assert.Equal(
            "nkit convert -i \"game.wua\" -o \"game.iso\"",
            Detector.GetCommandPreview("WUA", "ISO", "game.wua"));
    }

    [Fact]
    public void UnknownIsoPlatformDetection()
    {
        var res = Detector.DetectFile(WriteBytes(new byte[2048], "unidentified.iso"));
        Assert.Equal("ISO", res.Format);
        Assert.Equal("UNKNOWN", res.Platform);
        Assert.Equal("2.0 KB", res.SizeStr);
    }

    [Fact]
    public void MissingFileReportsError()
    {
        var res = Detector.DetectFile(InTmp("nope.iso"));
        Assert.True(res.HasError);
        Assert.Contains("File not found", res.Error);
    }

    [Theory]
    [InlineData("tom_jerry.bin.ecm", "ecm")]
    [InlineData("game.iso", "iso")]
    [InlineData("disc.cue", "cue")]
    [InlineData("archive.tar.gz", "gz")]
    [InlineData("game.nkit.iso", "nkit.iso")]
    public void GetExtension(string filename, string expected) =>
        Assert.Equal(expected, Detector.GetExtension(filename));

    [Theory]
    [InlineData("tom_jerry.bin.ecm", "bin", "tom_jerry.bin")]
    [InlineData("tom_jerry.bin.ecm", ".bin", "tom_jerry.bin")]
    [InlineData("game.iso", "chd", "game.chd")]
    [InlineData("disc.bin", "ecm", "disc.ecm")]
    public void GetOutputName(string input, string ext, string expected) =>
        Assert.Equal(expected, Detector.GetOutputName(input, ext));

    [Theory]
    [InlineData("tom_jerry.bin.ecm", "ECM", "ISO,BIN")]
    [InlineData("game.iso", "ISO", "CHD,CSO,ECM,XISO,RVZ,NKIT")]
    [InlineData("disc.bin", "BIN", "CHD,ECM")]
    [InlineData("disc.cue", "CUE", "CHD")]
    [InlineData("sonic.gdi", "GDI", "CHD")]
    [InlineData("halo.chd", "CHD", "ISO,BIN/CUE,GDI")]
    [InlineData("psp_game.cso", "CSO", "ISO")]
    [InlineData("psp_game.zso", "ZSO", "ISO")]
    [InlineData("game360.cci", "CCI", "ISO")]
    [InlineData("game360.zar", "ZAR", "ISO")]
    [InlineData("game.nkit.iso", "NKIT", "ISO")]
    public void DetectFileCases(string filename, string expectedFmt, string expectedTargets)
    {
        var res = Detector.DetectFile(WriteBytes(new byte[1024], filename));
        Assert.False(res.HasError);
        Assert.Equal(expectedFmt, res.Format);
        Assert.Equal(expectedTargets.Split(','), res.ValidTargets);
    }

    [Fact]
    public void XboxMagicDetection()
    {
        var magic = "MICROSOFT*XBOX*MEDIA"u8.ToArray();

        var fast = new byte[0x10000 + magic.Length + 1024];
        magic.CopyTo(fast, 0x10000);
        Assert.Equal("Xbox", Detector.DetectFile(WriteBytes(fast, "xbox_fast.iso")).Platform);

        var slowPath = InTmp("xbox_slow.iso");
        using (var fs = File.Create(slowPath))
        {
            fs.Position = 0x2090000;
            fs.Write(magic);
        }
        Assert.Equal("Xbox", Detector.DetectFile(slowPath).Platform);
    }

    [Theory]
    [InlineData("iso", 0x8000 + 8, "PLAYSTATION", "PS2")]
    [InlineData("bin", 0x9340, "Sony Computer Entertainment PlayStation", "PS1")]
    [InlineData("bin", 0x10, "SEGA SEGASATURN", "Saturn")]
    [InlineData("iso", 0x00, "SEGA SATURN ", "Saturn")]
    [InlineData("bin", 0x10, "SEGADISCSYSTEM", "Sega CD")]
    [InlineData("iso", 0x8000, "PSP_GAME", "PSP")]
    [InlineData("bin", 0x100, "NEO-GEO CD", "Neo Geo CD")]
    [InlineData("iso", 0x00, "SEGA SEGAKATANA", "Dreamcast")]
    [InlineData("bin", 0x10, "SEGA SEGAKATANA", "Dreamcast")]
    public void PlatformMagicDetection(string ext, int offset, string magic, string expectedPlatform)
    {
        var data = new byte[0x10000];
        Encoding.ASCII.GetBytes(magic).CopyTo(data, offset);
        Assert.Equal(expectedPlatform, Detector.DetectFile(WriteBytes(data, $"disc.{ext}")).Platform);
    }

    [Fact]
    public void CueSheetIsIdentifiedFromItsFirstTrack()
    {
        var track = new byte[0x10000];
        Encoding.ASCII.GetBytes("SEGA SEGASATURN").CopyTo(track, 0x10);
        WriteBytes(track, "Game (Track 1).bin");
        WriteBytes(new byte[2352], "Game (Track 2).bin");
        var cue = WriteText(
            """
            FILE "Game (Track 1).bin" BINARY
              TRACK 01 MODE1/2352
                INDEX 01 00:00:00
            FILE "Game (Track 2).bin" BINARY
              TRACK 02 AUDIO
                INDEX 01 00:00:00
            """,
            "Game.cue");

        var info = Detector.DetectFile(cue);
        Assert.Equal("CUE", info.Format);
        Assert.Equal("Saturn", info.Platform);
    }

    [Fact]
    public void CueSheetFallsBackToBinWithSameName()
    {
        var bin = new byte[0x10000];
        Encoding.ASCII.GetBytes("SEGA SEGAKATANA").CopyTo(bin, 0x10);
        WriteBytes(bin, "disc.bin");

        // No TRACK line, and a FILE entry pointing to a file that is not there
        Assert.Equal("Dreamcast", Detector.DetectFile(WriteText("""FILE "moved.bin" BINARY""", "disc.cue")).Platform);
        Assert.Equal("UNKNOWN", Detector.DetectFile(WriteText("""FILE "gone.bin" BINARY""", "lonely.cue")).Platform);
    }

    [Fact]
    public void GameCubeAndWiiMagicDetection()
    {
        var gc = new byte[0x40];
        new byte[] { 0xC2, 0x33, 0x9F, 0x3D }.CopyTo(gc, 0x1C);
        Assert.Equal("GameCube", Detector.DetectFile(WriteBytes(gc, "gc.iso")).Platform);

        var wii = new byte[0x40];
        new byte[] { 0x5D, 0x1C, 0x9E, 0xA3 }.CopyTo(wii, 0x18);
        Assert.Equal("Wii", Detector.DetectFile(WriteBytes(wii, "wii.iso")).Platform);
    }

    [Theory]
    [InlineData(2448u, "cd")]
    [InlineData(2048u, "dvd")]
    public void ChdV5TypeFromUnitBytes(uint unitBytes, string expected)
    {
        var header = new byte[124];
        "MComprHD"u8.CopyTo(header);
        header[15] = 5; // version, big-endian at offset 12
        header[60] = (byte)(unitBytes >> 24);
        header[61] = (byte)(unitBytes >> 16);
        header[62] = (byte)(unitBytes >> 8);
        header[63] = (byte)unitBytes;

        Assert.Equal(expected, Detector.DetectFile(WriteBytes(header, "game.chd")).ChdType);
    }

    [Fact]
    public void BinFindsPairedCue()
    {
        var bin = WriteBytes(new byte[2352], "disc.bin");
        var cue = WriteText("FILE \"disc.bin\" BINARY", "disc.cue");

        Assert.Equal(cue, Detector.DetectFile(bin).PairedCue);
        Assert.Equal(bin, Detector.DetectFile(cue).PairedBin);
    }

    [Fact]
    public void DetectFolderOnlyListsSupportedFiles()
    {
        WriteBytes(new byte[16], "a.iso");
        WriteBytes(new byte[16], "b.txt");
        WriteBytes(new byte[16], "c.nkit.iso");

        var results = Detector.DetectFolder(TmpDir);
        Assert.Equal(["a.iso", "c.nkit.iso"], results.Select(r => r.FileName).Order());
    }

    [Fact]
    public void ConfigXgdtoolPath() => Assert.NotEmpty(AppConfig.GetToolPath("xgdtool"));

    [Fact]
    public void ConfigRoundTrip()
    {
        var custom = InTmp("tools", "chdman.exe");
        Assert.True(AppConfig.SaveConfig(new Dictionary<string, string> { ["chdman"] = custom }));

        Assert.Equal(custom, AppConfig.GetToolPath("chdman"));
        Assert.Equal(string.Empty, AppConfig.LoadConfig()["maxcso"]);
        Assert.True(File.Exists(Path.Combine(TmpDir, "_config", "config.json")));
    }
}
