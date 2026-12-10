using System.IO.Compression;
using System.Text;
using OpenRom.Core;

namespace OpenRom.Core.Tests;

public class DiscToolsTests : TempDirTest
{
    private static readonly byte[] CdSync = [0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00];

    private static byte[] RawSector(byte mode)
    {
        var sector = new byte[2352];
        CdSync.CopyTo(sector, 0);
        sector[15] = mode;
        return sector;
    }

    [Theory]
    [InlineData(1, "MODE1/2352")]
    [InlineData(2, "MODE2/2352")]
    public void DetectBinModeFromSyncHeader(byte mode, string expected) =>
        Assert.Equal(expected, CueGenerator.DetectBinMode(WriteBytes(RawSector(mode), "disc.bin")));

    [Fact]
    public void DetectBinModeFallsBackToSize()
    {
        Assert.Equal("MODE1/2048", CueGenerator.DetectBinMode(WriteBytes(new byte[2048 * 3], "cooked.bin")));
        Assert.Equal("MODE2/2352", CueGenerator.DetectBinMode(WriteBytes(new byte[2352 * 2], "raw.bin")));
    }

    [Fact]
    public void GenerateCueWritesSingleTrackSheet()
    {
        var cue = CueGenerator.GenerateCue(WriteBytes(RawSector(1), "My Game.bin"));

        Assert.Equal(InTmp("My Game.cue"), cue);
        Assert.Equal(
            "FILE \"My Game.bin\" BINARY\n  TRACK 01 MODE1/2352\n    INDEX 01 00:00:00\n",
            File.ReadAllText(cue));
    }

    [Fact]
    public void MergeBinsConcatenatesTracksAndRebasesIndexes()
    {
        // Track 1: 150 data sectors. Track 2: 75 audio sectors with a 2-second pregap inside its file.
        WriteBytes(Enumerable.Repeat((byte)0x11, 150 * 2352).ToArray(), "game (Track 1).bin");
        WriteBytes(Enumerable.Repeat((byte)0x22, 225 * 2352).ToArray(), "game (Track 2).bin");
        var cue = WriteText(
            """
            FILE "game (Track 1).bin" BINARY
              TRACK 01 MODE2/2352
                INDEX 01 00:00:00
            FILE "game (Track 2).bin" BINARY
              TRACK 02 AUDIO
                INDEX 00 00:00:00
                INDEX 01 00:02:00
            """,
            "game.cue");

        var tracks = BinMerger.ParseCue(cue);
        Assert.Equal(2, tracks.Count);
        Assert.Equal("AUDIO", tracks[1].Mode);
        Assert.Equal("game (Track 2).bin", tracks[1].RelFile);
        Assert.Equal(2, tracks[1].Indexes.Count);

        var progress = new List<double>();
        var result = BinMerger.MergeBins(cue, InTmp("out"), progress.Add);

        Assert.Equal(375 * 2352, new FileInfo(result.MergedBinPath).Length);
        Assert.Equal(100.0, progress[^1]);

        var merged = File.ReadAllBytes(result.MergedBinPath);
        Assert.Equal(0x11, merged[150 * 2352 - 1]);
        Assert.Equal(0x22, merged[150 * 2352]);

        // Track 2's file starts 150 sectors (00:02:00) into the merged image
        Assert.Equal(
            "FILE \"game_merged.bin\" BINARY\n" +
            "  TRACK 01 MODE2/2352\n" +
            "    INDEX 01 00:00:00\n" +
            "  TRACK 02 AUDIO\n" +
            "    INDEX 00 00:02:00\n" +
            "    INDEX 01 00:04:00\n",
            File.ReadAllText(result.MergedCuePath));
    }

    [Fact]
    public void MergeBinsFailsOnMissingBin()
    {
        var cue = WriteText("FILE \"absent.bin\" BINARY\n  TRACK 01 MODE1/2352\n    INDEX 01 00:00:00\n", "x.cue");
        Assert.Throws<FileNotFoundException>(() => BinMerger.MergeBins(cue));
    }

    [Fact]
    public void M3uUsesRelativePathsAndStripsDiscTag()
    {
        var d1 = WriteBytes([1], "discs", "Final Game (USA) (Disc 1).chd");
        var d2 = WriteBytes([1], "discs", "Final Game (USA) (Disc 2).chd");

        var m3u = M3uGenerator.GenerateM3u([d1, d2], TmpDir);

        Assert.Equal(InTmp("Final Game (USA).m3u"), m3u);
        Assert.Equal(
            "discs\\Final Game (USA) (Disc 1).chd\ndiscs\\Final Game (USA) (Disc 2).chd\n",
            File.ReadAllText(m3u));
    }

    [Fact]
    public void M3uAbsoluteWithExplicitFile()
    {
        var d1 = WriteBytes([1], "a.chd");
        var m3u = M3uGenerator.GenerateM3u([d1], InTmp("lists", "custom.m3u"), relative: false);

        Assert.Equal(InTmp("lists", "custom.m3u"), m3u);
        Assert.Equal(d1 + "\n", File.ReadAllText(m3u));
    }

    [Fact]
    public void M3uRejectsMissingDisc() =>
        Assert.Throws<FileNotFoundException>(() => M3uGenerator.GenerateM3u([InTmp("nope.chd")], TmpDir));

    private string WriteGdi(int sectorSize, byte[] track3)
    {
        WriteBytes(new byte[sectorSize], "track01.bin");
        WriteBytes(new byte[2352], "track02.raw");
        WriteBytes(track3, "track03.bin");
        return WriteText(
            $"3\n1 0 4 {sectorSize} track01.bin 0\n2 756 0 2352 track02.raw 0\n3 45000 4 {sectorSize} \"track03.bin\" 0\n",
            "disc.gdi");
    }

    private static byte[] SampleIpBin()
    {
        var ip = Enumerable.Repeat((byte)0x20, 2048).ToArray();
        void Put(int offset, string text) => Encoding.ASCII.GetBytes(text).CopyTo(ip, offset);
        Put(0x00, "SEGA SEGAKATANA");
        Put(0x10, "SEGA ENTERPRISES");
        Put(0x20, "T-1234N");
        Put(0x2A, "V1.001");
        Put(0x30, "20000101");
        Put(0x38, "1ST_READ");
        Put(0x50, "J");
        Put(0x58, "0799A10");
        Put(0x60, "MY GAME");
        ip[0x400] = 0xAB; // bootstrap payload that must survive edits
        return ip;
    }

    [Fact]
    public void ParseGdiAndExtractIpBinFromRawSector()
    {
        var sector = new byte[2352];
        SampleIpBin().CopyTo(sector, 16);
        var gdi = WriteGdi(2352, sector);

        var tracks = GdiReader.ParseGdi(gdi);
        Assert.Equal(3, tracks.Count);
        Assert.Equal(45000, tracks[2].Lba);
        Assert.Equal(InTmp("track03.bin"), tracks[2].FileName);
        Assert.Equal(2352, tracks[2].FileSize);
        Assert.Equal("Audio", tracks[1].ToJson()["type"]);
        Assert.Equal("track03.bin", tracks[2].ToJson()["filename"]);

        Assert.Equal(SampleIpBin(), GdiReader.ExtractIpBinFromGdi(gdi));
    }

    [Fact]
    public void ExtractIpBinFromCookedSector() =>
        Assert.Equal(SampleIpBin(), GdiReader.ExtractIpBinFromGdi(WriteGdi(2048, SampleIpBin())));

    [Fact]
    public void IpBinReadEditWriteRoundTrip()
    {
        var path = WriteBytes(SampleIpBin(), "IP.BIN");

        var ip = IpBinEditor.Read(path);
        Assert.Equal("SEGA SEGAKATANA", ip["hardware_id"]);
        Assert.Equal("T-1234N", ip["product_number"]);
        Assert.Equal("MY GAME", ip["product_name"]);
        Assert.Equal(["Japan"], ip.Regions);
        Assert.Equal(
            IpBinEditor.Fields.Select(f => f.Name),
            ip.Fields.Keys);

        ip["product_name"] = "RENAMED GAME";
        IpBinEditor.SetRegionFree(ip);
        IpBinEditor.SetVgaEnabled(ip);
        var outPath = InTmp("IP_OUT.BIN");
        IpBinEditor.Write(ip, outPath);

        var written = File.ReadAllBytes(outPath);
        Assert.Equal(2048, written.Length);
        Assert.Equal(0xAB, written[0x400]);
        Assert.Equal("RENAMED GAME    ", Encoding.ASCII.GetString(written, 0x60, 16));
        Assert.Equal("JUE     ", Encoding.ASCII.GetString(written, 0x50, 8));
        // 0x0799A10 | VGA bit (1 << 4) = 0x0799A10 (already set) -> padded to 8 digits
        Assert.Equal("00799A10", Encoding.ASCII.GetString(written, 0x58, 8));

        var reread = IpBinEditor.Read(outPath);
        Assert.Equal(["Japan", "USA", "Europe"], reread.Regions);
    }

    [Fact]
    public void VgaFlagIsOrOfBit4()
    {
        var bytes = SampleIpBin();
        Encoding.ASCII.GetBytes("0000000 ").CopyTo(bytes, 0x58);
        var ip = IpBinEditor.Parse(bytes);

        Assert.Equal("00000010", IpBinEditor.SetVgaEnabled(ip)["peripherals"]);
    }

    [Fact]
    public void IpBinRejectsForeignFiles()
    {
        Assert.Throws<InvalidDataException>(() => IpBinEditor.Read(WriteBytes(new byte[100], "small.bin")));
        Assert.Throws<InvalidDataException>(() => IpBinEditor.Read(WriteBytes(new byte[2048], "zeros.bin")));
    }

    [Fact]
    public void ZipCompressAndExtractRoundTrip()
    {
        var rom = WriteBytes(Enumerable.Range(0, 5000).Select(i => (byte)i).ToArray(), "roms", "game.sfc");
        var progress = new List<double>();
        var compressor = new Compressor(onProgress: (_, pct) => progress.Add(pct));

        var zipJob = new CompressionJob { FilePath = rom, OutputDir = InTmp("zipped"), Level = "ULTRA" };
        Assert.True(compressor.Compress(zipJob), zipJob.Error);
        Assert.Equal("Done", zipJob.Status);
        Assert.Equal("ultra", zipJob.Level);
        Assert.Equal(100.0, progress[^1]);

        var zipPath = InTmp("zipped", "game.zip");
        using (var zip = ZipFile.OpenRead(zipPath))
        {
            Assert.Equal(["game.sfc"], zip.Entries.Select(e => e.FullName));
        }

        var unzipJob = new CompressionJob { FilePath = zipPath, OutputDir = InTmp("unzipped"), Format = "extract" };
        Assert.True(compressor.Compress(unzipJob), unzipJob.Error);
        Assert.Equal(File.ReadAllBytes(rom), File.ReadAllBytes(InTmp("unzipped", "game.sfc")));
    }

    [Fact]
    public void ZipDirectoryKeepsFolderNameAndCanDeleteSource()
    {
        WriteBytes([1, 2, 3], "MyDisc", "a.bin");
        WriteBytes([4, 5], "MyDisc", "sub", "b.bin");

        var job = new CompressionJob { FilePath = InTmp("MyDisc"), OutputDir = TmpDir, DeleteSource = true };
        Assert.True(new Compressor().Compress(job), job.Error);

        using (var zip = ZipFile.OpenRead(InTmp("MyDisc.zip")))
        {
            Assert.Equal(
                ["MyDisc/a.bin", "MyDisc/sub/b.bin"],
                zip.Entries.Select(e => e.FullName.Replace('\\', '/')).Order());
        }
        Assert.False(Directory.Exists(InTmp("MyDisc")));
    }

    [Fact]
    public void AlreadyCompressedFilesAreSkipped()
    {
        var job = new CompressionJob { FilePath = WriteBytes([1], "game.chd"), OutputDir = InTmp("out") };

        Assert.True(new Compressor().Compress(job));
        Assert.Equal("Skipped (already compressed)", job.Error);
        Assert.False(Directory.Exists(InTmp("out")));
    }

    [Fact]
    public void ExtractRejectsZipSlip()
    {
        var zipPath = InTmp("evil.zip");
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            using var s = zip.CreateEntry("../evil.txt").Open();
            s.Write("malicious payload"u8);
        }

        var job = new CompressionJob { FilePath = zipPath, OutputDir = InTmp("out"), Format = "extract" };
        Assert.False(new Compressor().Extract(job));
        Assert.Contains("Zip Slip", job.Error);
        Assert.False(File.Exists(InTmp("evil.txt")));
    }
}
