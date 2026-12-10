using OpenRom.Core;

namespace OpenRom.Core.Tests;

public class RomToolsTests : TempDirTest
{
    private static readonly byte[] NesHeader = [0x4E, 0x45, 0x53, 0x1A, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];

    private static byte[] NesRom() => [.. NesHeader, .. Enumerable.Repeat((byte)0xFF, 100)];

    // ---- Header remover ----

    [Fact]
    public void NesHeaderDetectionAndRemoval()
    {
        var romPath = WriteBytes(NesRom(), "game.nes");

        var det = HeaderRemover.DetectHeader(romPath);
        Assert.Equal(new HeaderInfo("NES", 16, true, "certain"), det);

        var cleanPath = HeaderRemover.RemoveHeader(romPath, InTmp("output"), backup: false);
        Assert.Equal(Enumerable.Repeat((byte)0xFF, 100), File.ReadAllBytes(cleanPath));
        Assert.Equal(116, new FileInfo(romPath).Length);
    }

    [Fact]
    public void InPlaceRemovalKeepsBackupAndStripsHeader()
    {
        var romPath = WriteBytes(NesRom(), "game.nes");

        var cleanPath = HeaderRemover.RemoveHeader(romPath);

        Assert.Equal(romPath, cleanPath);
        Assert.Equal(Enumerable.Repeat((byte)0xFF, 100), File.ReadAllBytes(romPath));
        Assert.Equal(NesRom(), File.ReadAllBytes(romPath + ".bak"));
    }

    [Fact]
    public void HeaderlessRomIsCopiedUntouched()
    {
        var body = Enumerable.Repeat((byte)0x42, 2048).ToArray();
        var romPath = WriteBytes(body, "clean.gb");

        Assert.Equal(new HeaderInfo("GB/GBC", 0, false, "certain"), HeaderRemover.DetectHeader(romPath));
        Assert.Equal(body, File.ReadAllBytes(HeaderRemover.RemoveHeader(romPath, InTmp("output"))));
    }

    [Fact]
    public void SnesCopierHeaderDetection()
    {
        // LoROM internal header at 0x7FC0, checksum/complement pair at +0x1C..0x1F
        var rom = new byte[0x8000];
        rom[0x7FC0 + 0x1C] = 0x34;
        rom[0x7FC0 + 0x1D] = 0x12; // complement 0x1234
        rom[0x7FC0 + 0x1E] = 0xCB;
        rom[0x7FC0 + 0x1F] = 0xED; // checksum 0xEDCB

        Assert.Equal(
            new HeaderInfo("SNES", 0, false, "certain"),
            HeaderRemover.DetectHeader(WriteBytes(rom, "clean.sfc")));

        Assert.Equal(
            new HeaderInfo("SNES", 512, true, "certain"),
            HeaderRemover.DetectHeader(WriteBytes([.. new byte[512], .. rom], "headered.smc")));

        Assert.Equal(
            new HeaderInfo("SNES", 512, true, "likely"),
            HeaderRemover.DetectHeader(WriteBytes(new byte[1024 + 512], "guess.smc")));
    }

    [Fact]
    public void UnsupportedExtensionHasNoHeaderInfo() =>
        Assert.Null(HeaderRemover.DetectHeader(WriteBytes(new byte[16], "game.iso")));

    // ---- 1G1R ----

    [Theory]
    [InlineData("Super Mario World (USA) (Rev 1).sfc", "Super Mario World")]
    [InlineData("Sonic the Hedgehog (Europe) [!].bin", "Sonic the Hedgehog")]
    [InlineData("Chrono Trigger (Japan) (v1.1).smc", "Chrono Trigger")]
    public void ExtractCleanTitle(string filename, string expected) =>
        Assert.Equal(expected, OneGOneR.ExtractCleanTitle(filename));

    [Fact]
    public void RegionPriorityPicksUsaOverEuropeAndJapan()
    {
        foreach (var region in new[] { "USA", "Europe", "Japan" })
        {
            WriteBytes([1, 2, 3], $"Super Mario World ({region}).sfc");
        }

        var summary = OneGOneR.Filter(TmpDir, ["USA", "Europe", "Japan"], dryRun: true);

        Assert.Equal(3, summary.TotalFiles);
        Assert.Equal(1, summary.KeptCount);
        Assert.Equal(2, summary.MovedCount);
        Assert.Equal("Super Mario World (USA).sfc", summary.Results.Single(r => r.IsWinner).FileName);
        Assert.Equal(
            ["Super Mario World (Europe).sfc", "Super Mario World (Japan).sfc"],
            summary.Results.Where(r => !r.IsWinner).Select(r => r.FileName));
    }

    [Fact]
    public void RegionPriorityIsConfigurable()
    {
        WriteBytes([1], "Game (USA).sfc");
        WriteBytes([1], "Game (Japan).sfc");

        var summary = OneGOneR.Filter(TmpDir, ["Japan", "USA"], dryRun: true);
        Assert.Equal("Game (Japan).sfc", summary.Results.Single(r => r.IsWinner).FileName);
    }

    [Fact]
    public void PrefersRevisionThenVerifiedDump()
    {
        WriteBytes([1], "Zelda (USA).sfc");
        WriteBytes([1], "Zelda (USA) (Rev 1).sfc");
        WriteBytes([1], "Metroid (USA) [b1].sfc");
        WriteBytes([1], "Metroid (USA) [!].sfc");
        WriteBytes([1], "Kirby (USA) (v1.0).sfc");
        WriteBytes([1], "Kirby (USA) (v1.2).sfc");

        var winners = OneGOneR.Filter(TmpDir, dryRun: true).Results.Where(r => r.IsWinner).Select(r => r.FileName);

        Assert.Equal(
            ["Kirby (USA) (v1.2).sfc", "Metroid (USA) [!].sfc", "Zelda (USA) (Rev 1).sfc"],
            winners.Order());
    }

    [Fact]
    public void MovesDuplicatesUnlessDryRun()
    {
        var usa = WriteBytes([1], "Metroid (USA).sfc");
        var eur = WriteBytes([1], "Metroid (Europe).sfc");

        var dry = OneGOneR.Filter(TmpDir, ["USA", "Europe"], dryRun: true);
        Assert.Equal(1, dry.MovedCount);
        Assert.True(File.Exists(eur));
        Assert.False(Directory.Exists(InTmp("_duplicates")));

        var real = OneGOneR.Filter(TmpDir, ["USA", "Europe"]);
        Assert.Equal(1, real.MovedCount);
        Assert.True(File.Exists(usa));
        Assert.False(File.Exists(eur));
        Assert.True(File.Exists(InTmp("_duplicates", "Metroid (Europe).sfc")));
    }

    // ---- DAT renamer ----

    private const string GameBoyDat =
        """
        <?xml version="1.0"?>
        <!DOCTYPE datafile PUBLIC "-//Logiqx//DTD DAT//EN" "http://www.logiqx.com/Dats/datafile.dtd">
        <datafile>
        	<header>
        		<name>Nintendo - Game Boy</name>
        		<description>Nintendo - Game Boy</description>
        		<version>2023</version>
        		<author>No-Intro</author>
        		<url>http://www.no-intro.org</url>
        	</header>
        	<game name="Super Mario Land (World)">
        		<description>Super Mario Land &amp; Friends</description>
        		<rom name="Super Mario Land (World).gb" size="9" crc="CBF43926" md5="11111111111111111111111111111111" sha1="2222222222222222222222222222222222222222"/>
        	</game>
        </datafile>
        """;

    [Fact]
    public void Crc32Calculation()
    {
        Assert.Equal("cbf43926", RomRenamer.CalcCrc32(WriteText("123456789", "test.bin")));
        Assert.Equal(0xCBF43926u, RomRenamer.GetCrc32("123456789"u8));
        Assert.Equal(0xCBF43926u, RomRenamer.GetCrc32("6789"u8, RomRenamer.GetCrc32("12345"u8)));
        Assert.Equal("00000000", RomRenamer.CalcCrc32(WriteBytes([], "empty.bin")));
    }

    [Fact]
    public void DatParsingIndexingAndImport()
    {
        var datPath = WriteText(GameBoyDat, "sample.dat");

        var index = RomRenamer.LoadDatIndex(datPath);
        var entry = index["cbf43926"];
        Assert.Same(entry, index["cbf43926_9"]);
        Assert.Equal("Super Mario Land (World)", entry.Name);
        Assert.Equal("Super Mario Land & Friends", entry.Description);
        Assert.Equal("Super Mario Land (World).gb", entry.RomName);
        Assert.Equal(9, entry.Size);
        Assert.Equal("2222222222222222222222222222222222222222", entry.Sha1);

        var imported = RomRenamer.ImportDat(datPath);
        Assert.Equal("Nintendo - Game Boy", imported.Name);
        Assert.Equal("No-Intro", imported.Source);
        Assert.Equal(1, imported.GameCount);
        Assert.Equal(Path.Combine(TmpDir, "_config", "dats", "Nintendo - Game Boy.dat"), imported.StoredPath);

        var listed = Assert.Single(RomRenamer.ListDats());
        Assert.Equal("Nintendo - Game Boy", listed.Name);
        Assert.Equal(imported.StoredPath, listed.StoredPath);

        RomRenamer.RemoveDat(imported.StoredPath!);
        Assert.Empty(RomRenamer.ListDats());
    }

    [Fact]
    public void ScanFolderConsolidatesMultipleDatsAndRenames()
    {
        var gbDat = WriteText(GameBoyDat, "gb.dat");
        var nesDat = WriteText(
            """
            <?xml version="1.0"?>
            <datafile>
            	<header>
            		<name>Nintendo - NES</name>
            		<url>http://redump.org</url>
            	</header>
            	<game name="Super Mario Bros.">
            		<description>Super Mario Bros.</description>
            		<rom name="Super Mario Bros.nes" size="40960" crc="00000000"/>
            	</game>
            </datafile>
            """,
            "nes.dat");

        var rom = WriteText("123456789", "roms", "mario.gb");
        WriteText("unrelated", "roms", "notes.txt");
        WriteText("something else", "roms", "other.gb");

        var warnings = new List<string>();
        var results = RomRenamer.ScanFolder(
            InTmp("roms"),
            [gbDat, nesDat, InTmp("missing.dat")],
            onProgress: (name, _) => { if (name.StartsWith("[WARN]")) warnings.Add(name); });

        Assert.Equal(["mario.gb", "other.gb"], results.Select(r => r.FileName));
        Assert.Contains("missing.dat", Assert.Single(warnings));

        var mario = results[0];
        Assert.True(mario.Matched);
        Assert.Equal("cbf43926", mario.Crc32);
        Assert.Equal("Super Mario Land (World)", mario.CanonicalName);
        Assert.Equal("Super Mario Land (World).gb", mario.SuggestedFileName);
        Assert.Equal("No-Intro", mario.DatSource);
        Assert.False(results[1].Matched);
        Assert.Equal("other.gb", results[1].SuggestedFileName);

        var dry = Assert.Single(RomRenamer.RenameRoms(results));
        Assert.True(dry.Success);
        Assert.True(File.Exists(rom));

        var real = Assert.Single(RomRenamer.RenameRoms(results, dryRun: false));
        Assert.True(real.Success, real.Error);
        Assert.False(File.Exists(rom));
        Assert.Equal("123456789", File.ReadAllText(InTmp("roms", "Super Mario Land (World).gb")));
    }

    [Fact]
    public void CompositeLookupPreventsCrc32Collisions()
    {
        var datPath = WriteText(
            """
            <?xml version="1.0"?>
            <datafile>
            	<header>
            		<name>Collision DAT</name>
            		<url>http://www.no-intro.org</url>
            	</header>
            	<game name="Game B Collision">
            		<description>Game B Collision</description>
            		<rom name="Game B.gb" size="100" crc="cbf43926"/>
            	</game>
            	<game name="Game A">
            		<description>Game A</description>
            		<rom name="Game A.gb" size="9" crc="cbf43926"/>
            	</game>
            </datafile>
            """,
            "collision.dat");

        WriteText("123456789", "roms", "sample.gb");

        var hit = Assert.Single(RomRenamer.ScanFolder(InTmp("roms"), [datPath]));
        Assert.True(hit.Matched);
        Assert.Equal("Game A", hit.CanonicalName);
        Assert.Equal("Game A.gb", hit.SuggestedFileName);

        // Same CRC-32 as nothing in the DAT at this size
        File.Delete(InTmp("roms", "sample.gb"));
        WriteBytes(Enumerable.Repeat((byte)0x31, 50).ToArray(), "roms", "mismatch.gb");
        Assert.False(Assert.Single(RomRenamer.ScanFolder(InTmp("roms"), [datPath])).Matched);
    }

    [Fact]
    public void RenameRefusesToOverwriteExistingTarget()
    {
        var datPath = WriteText(GameBoyDat, "gb.dat");
        WriteText("123456789", "roms", "mario.gb");
        WriteText("already here", "roms", "Super Mario Land (World).gb");

        var results = RomRenamer.ScanFolder(InTmp("roms"), [datPath]);
        var rename = Assert.Single(RomRenamer.RenameRoms(results, dryRun: false));

        Assert.False(rename.Success);
        Assert.Contains("Target already exists", rename.Error);
        Assert.Equal("already here", File.ReadAllText(InTmp("roms", "Super Mario Land (World).gb")));
    }
}
