using System.Buffers.Binary;
using System.Text;
using OpenRom.Core;

namespace OpenRom.Core.Tests;

/// <summary>Platform detection on disc images laid out like real dumps.</summary>
public class DiscPlatformTests : TempDirTest
{
    /// <summary>
    /// Minimal ISO9660 volume: PVD at sector 16, root directory at 20, SYSTEM.CNF at 23.
    /// </summary>
    /// <param name="sectorSize">2048 (cooked) or 2352 (raw).</param>
    /// <param name="userData">Offset of the 2048 data bytes inside a sector (0, 16 or 24).</param>
    /// <param name="systemCnf">Null = no SYSTEM.CNF on the disc.</param>
    private static byte[] BuildVolume(int sectorSize, int userData, string systemId, string? systemCnf)
    {
        var image = new byte[32 * sectorSize];
        Span<byte> Sector(int lba) => image.AsSpan(lba * sectorSize + userData, 2048);

        var pvd = Sector(16);
        pvd[0] = 0x01;
        "CD001"u8.CopyTo(pvd[1..]);
        Encoding.ASCII.GetBytes(systemId.PadRight(32)).CopyTo(pvd[8..]);
        pvd[156] = 34;
        BinaryPrimitives.WriteUInt32LittleEndian(pvd[(156 + 2)..], 20);
        BinaryPrimitives.WriteUInt32LittleEndian(pvd[(156 + 10)..], 2048);

        var pos = 0;
        void AddEntry(byte[] name, uint lba, uint size)
        {
            var length = (33 + name.Length + 1) & ~1;
            var record = Sector(20).Slice(pos, length);
            record[0] = (byte)length;
            BinaryPrimitives.WriteUInt32LittleEndian(record[2..], lba);
            BinaryPrimitives.WriteUInt32LittleEndian(record[10..], size);
            record[32] = (byte)name.Length;
            name.CopyTo(record[33..]);
            pos += length;
        }

        AddEntry([0x00], 20, 2048); // "."
        AddEntry([0x01], 20, 2048); // ".."
        AddEntry(Encoding.ASCII.GetBytes("PSX.EXE;1"), 24, 2048);
        if (systemCnf != null)
        {
            AddEntry(Encoding.ASCII.GetBytes("SYSTEM.CNF;1"), 23, (uint)systemCnf.Length);
            Encoding.ASCII.GetBytes(systemCnf).CopyTo(Sector(23));
        }

        return image;
    }

    private const string Ps1Config = "BOOT = cdrom:\\SLUS_005.94;1\r\nTCB = 4\r\nEVENT = 16\r\n";
    private const string Ps2Config = "BOOT2 = cdrom0:\\SLUS_200.62;1\r\nVER = 1.00\r\nVMODE = NTSC\r\n";

    private string WriteCue(string name, params string[] lines) => WriteText(string.Join("\n", lines) + "\n", name);

    [Fact]
    public void PlayStationCueIsReadFromItsRawMode2Track()
    {
        WriteBytes(BuildVolume(2352, 24, "PLAYSTATION", Ps1Config), "Crash (USA).bin");
        var cue = WriteCue(
            "Crash (USA).cue",
            "FILE \"Crash (USA).bin\" BINARY",
            "  TRACK 01 MODE2/2352",
            "    INDEX 01 00:00:00");

        Assert.Equal("PS1", Detector.DetectFile(cue).Platform);
        Assert.Equal("PS1", Detector.DetectFile(InTmp("Crash (USA).bin")).Platform);
    }

    [Theory]
    [InlineData(2352, 24, "bin")] // CD-based PS2 game, raw dump
    [InlineData(2048, 0, "iso")] // DVD
    public void PlayStation2IsToldApartBySystemCnf(int sectorSize, int userData, string ext) =>
        Assert.Equal(
            "PS2",
            Detector.DetectFile(WriteBytes(BuildVolume(sectorSize, userData, "PLAYSTATION", Ps2Config), $"game.{ext}")).Platform);

    [Fact]
    public void PlayStation1IsoIsNotMistakenForPs2() =>
        Assert.Equal(
            "PS1",
            Detector.DetectFile(WriteBytes(BuildVolume(2048, 0, "PLAYSTATION", Ps1Config), "game.iso")).Platform);

    [Fact]
    public void EarlyPlayStationDiscWithoutSystemCnfIsPs1() =>
        Assert.Equal(
            "PS1",
            Detector.DetectFile(WriteBytes(BuildVolume(2352, 24, "PLAYSTATION", systemCnf: null), "early.bin")).Platform);

    [Fact]
    public void OtherIso9660VolumesStayUnknown() =>
        Assert.Equal(
            "UNKNOWN",
            Detector.DetectFile(WriteBytes(BuildVolume(2048, 0, "Win32", systemCnf: null), "data.iso")).Platform);

    /// <summary>Data track of a PC Engine CD: the boot block is the second sector.</summary>
    private static byte[] PcEngineDataTrack(int sectorSize, int userData)
    {
        var track = new byte[16 * sectorSize];
        "PC Engine CD-ROM SYSTEM"u8.CopyTo(track.AsSpan(sectorSize + userData + 0x20));
        return track;
    }

    [Fact]
    public void PcEngineCueSkipsTheLeadingAudioTrack()
    {
        WriteBytes(new byte[75 * 2352], "Ys (Track 1).bin");
        WriteBytes(PcEngineDataTrack(2352, 16), "Ys (Track 2).bin");
        var cue = WriteCue(
            "Ys.cue",
            "FILE \"Ys (Track 1).bin\" BINARY",
            "  TRACK 01 AUDIO",
            "    INDEX 01 00:00:00",
            "FILE \"Ys (Track 2).bin\" BINARY",
            "  TRACK 02 MODE1/2352",
            "    INDEX 00 00:00:00",
            "    INDEX 01 00:00:00");

        Assert.Equal("PC-Engine CD", Detector.DetectFile(cue).Platform);
        // The data track on its own is recognised too
        Assert.Equal("PC-Engine CD", Detector.DetectFile(InTmp("Ys (Track 2).bin")).Platform);
    }

    [Fact]
    public void PcEngineSingleBinIsReadAtTheDataTrackOffset()
    {
        // 3 seconds of audio (225 sectors), then the data track
        byte[] image = [.. new byte[225 * 2352], .. PcEngineDataTrack(2352, 16)];
        WriteBytes(image, "Gate.bin");
        var cue = WriteCue(
            "Gate.cue",
            "FILE \"Gate.bin\" BINARY",
            "  TRACK 01 AUDIO",
            "    INDEX 01 00:00:00",
            "  TRACK 02 MODE1/2352",
            "    INDEX 00 00:02:00",
            "    INDEX 01 00:03:00");

        Assert.Equal("PC-Engine CD", Detector.DetectFile(cue).Platform);
        // The BIN finds its CUE by name and uses the same offset
        Assert.Equal("PC-Engine CD", Detector.DetectFile(InTmp("Gate.bin")).Platform);
    }

    [Theory]
    [InlineData("iso", 0x00)] // cooked 2048-byte sectors
    [InlineData("bin", 0x10)] // raw Mode 1 sectors
    public void ThreeDoIsRecognisedByItsOperaVolumeHeader(string ext, int offset)
    {
        var image = new byte[16 * 2352];
        new byte[] { 0x01, 0x5A, 0x5A, 0x5A, 0x5A, 0x5A, 0x01, 0x00 }.CopyTo(image, offset);
        "CD-ROM"u8.CopyTo(image.AsSpan(offset + 0x28));

        Assert.Equal("3DO", Detector.DetectFile(WriteBytes(image, $"game.{ext}")).Platform);
    }

    [Fact]
    public void ThreeDoCueIsConvertedAsCd()
    {
        var image = new byte[16 * 2352];
        new byte[] { 0x01, 0x5A, 0x5A, 0x5A, 0x5A, 0x5A, 0x01 }.CopyTo(image, 0x10);
        WriteBytes(image, "Need for Speed.bin");
        var cue = WriteCue(
            "Need for Speed.cue",
            "FILE \"Need for Speed.bin\" BINARY",
            "  TRACK 01 MODE1/2352",
            "    INDEX 01 00:00:00");

        Assert.Equal("3DO", Detector.DetectFile(cue).Platform);

        // As an ISO it must go through "createcd", without the CD / DVD question
        var iso = WriteBytes(image[0x10..], "Need for Speed.iso");
        AppConfig.SaveConfig(new Dictionary<string, string> { ["chdman"] = InTmp("missing_chdman.exe") });
        var logs = new List<string>();
        var job = new ConversionJob { FilePath = iso, OutputDir = TmpDir, TargetFormat = "CHD" };
        new Converter(logs.Add).Convert(job);
        Assert.Contains("Tool not found", job.Error);
    }

    [Theory]
    [InlineData("iso", 2048, 0)] // cooked sectors
    [InlineData("bin", 2352, 24)] // raw Mode 2, the usual CD-i dump
    public void CdiIsRecognisedByItsDiscLabel(string ext, int sectorSize, int userData)
    {
        var image = new byte[32 * sectorSize];
        var label = image.AsSpan(16 * sectorSize + userData);
        label[0] = 0x01;
        "CD-I "u8.CopyTo(label[1..]);
        "CD-RTOS"u8.CopyTo(label[8..]);

        Assert.Equal("CD-i", Detector.DetectFile(WriteBytes(image, $"game.{ext}")).Platform);
    }

    [Fact]
    public void PcFxCueSkipsTheLeadingAudioTrack()
    {
        var data = new byte[16 * 2352];
        "PC-FX:Hu_CD-ROM "u8.CopyTo(data.AsSpan(0x10));
        WriteBytes(new byte[75 * 2352], "Game (Track 1).bin");
        WriteBytes(data, "Game (Track 2).bin");
        var cue = WriteCue(
            "Game.cue",
            "FILE \"Game (Track 1).bin\" BINARY",
            "  TRACK 01 AUDIO",
            "    INDEX 01 00:00:00",
            "FILE \"Game (Track 2).bin\" BINARY",
            "  TRACK 02 MODE1/2352",
            "    INDEX 01 00:00:00");

        Assert.Equal("PC-FX", Detector.DetectFile(cue).Platform);
    }

    /// <summary>Raw Mode 1 data track of a PC-FX disc: sync pattern, then the boot header.</summary>
    private static byte[] PcFxDataTrack(int sectors = 16)
    {
        var data = new byte[sectors * 2352];
        for (var sector = 0; sector < sectors; sector++)
        {
            var start = data.AsSpan(sector * 2352);
            start[1..11].Fill(0xFF);
            start[15] = 0x01;
        }
        "PC-FX:Hu_CD-ROM "u8.CopyTo(data.AsSpan(0x10));
        return data;
    }

    [Fact]
    public void PcFxSingleBinWithoutCueIsScannedForItsDataTrack()
    {
        // 40 seconds of audio (no sync pattern), then the data track, and no CUE sheet at all
        var audio = new byte[40 * 75 * 2352];
        new Random(5).NextBytes(audio);
        byte[] image = [.. audio, .. PcFxDataTrack()];

        Assert.Equal("PC-FX", Detector.DetectFile(WriteBytes(image, "Battle Heat (Japan).bin")).Platform);
    }

    /// <summary>
    /// Layout of a real PC-FX disc: audio warning, a PC Engine style data track (so that a PC Engine
    /// shows a "wrong console" screen), audio again, and only then the PC-FX data track.
    /// </summary>
    private static byte[] RealisticPcFxDisc()
    {
        static byte[] Audio(int seed, int sectors)
        {
            var audio = new byte[sectors * 2352];
            new Random(seed).NextBytes(audio);
            return audio;
        }

        // 300 sectors = 4 seconds, the shortest track a CD allows
        var warningTrack = PcFxDataTrack(300);
        warningTrack.AsSpan(0x10, 16).Clear();
        "PC Engine CD-ROM SYSTEM"u8.CopyTo(warningTrack.AsSpan(2352 + 0x10 + 0x20));

        return [.. Audio(1, 4170), .. warningTrack, .. Audio(2, 1000), .. PcFxDataTrack(300), .. Audio(3, 500)];
    }

    [Fact]
    public void PcFxDiscWithPcEngineWarningTrackIsNotTakenForPcEngine()
    {
        var bin = WriteBytes(RealisticPcFxDisc(), "Battle Heat.bin");
        Assert.Equal("PC-FX", Detector.DetectFile(bin).Platform);

        // Same disc described by a CUE sheet
        var cue = WriteCue(
            "Battle Heat.cue",
            "FILE \"Battle Heat.bin\" BINARY",
            "  TRACK 01 AUDIO",
            "    INDEX 01 00:00:00",
            "  TRACK 02 MODE1/2352",
            "    INDEX 01 00:55:45",
            "  TRACK 03 AUDIO",
            "    INDEX 01 00:59:45",
            "  TRACK 04 MODE1/2352",
            "    INDEX 01 01:12:70",
            "  TRACK 05 AUDIO",
            "    INDEX 01 01:16:70");
        Assert.Equal("PC-FX", Detector.DetectFile(cue).Platform);
    }

    // ---- Systems inside CHD files (needs the real chdman, which is not part of the repository) ----

    private string? ToChd(string source, string? media = null)
    {
        if (!File.Exists(AppConfig.GetToolPath("chdman"))) return null;

        var job = new ConversionJob { FilePath = source, OutputDir = InTmp("chd"), TargetFormat = "CHD", Media = media };
        Directory.CreateDirectory(job.OutputDir);
        Assert.True(new Converter().Convert(job), job.Error);
        return InTmp("chd", Path.GetFileNameWithoutExtension(source) + ".chd");
    }

    [Fact]
    public void PlayStationIsRecognisedInsideACdChd()
    {
        WriteBytes(BuildVolume(2352, 24, "PLAYSTATION", Ps1Config), "Crash.bin");
        var chd = ToChd(WriteCue("Crash.cue", "FILE \"Crash.bin\" BINARY", "  TRACK 01 MODE2/2352", "    INDEX 01 00:00:00"));
        if (chd == null) return;

        Assert.Equal("cd", Detector.DetectFile(chd).ChdType);
        Assert.Equal("PS1", ChdInspector.GuessPlatform(chd));
    }

    [Fact]
    public void PcFxIsRecognisedInsideAChdDespiteItsLeadingTracks()
    {
        WriteBytes(RealisticPcFxDisc(), "Battle Heat.bin");
        var chd = ToChd(WriteCue(
            "Battle Heat.cue",
            "FILE \"Battle Heat.bin\" BINARY",
            "  TRACK 01 AUDIO",
            "    INDEX 01 00:00:00",
            "  TRACK 02 MODE1/2352",
            "    INDEX 01 00:55:45",
            "  TRACK 03 AUDIO",
            "    INDEX 01 00:59:45",
            "  TRACK 04 MODE1/2352",
            "    INDEX 01 01:12:70",
            "  TRACK 05 AUDIO",
            "    INDEX 01 01:16:70"));
        if (chd == null) return;

        Assert.Equal("PC-FX", ChdInspector.GuessPlatform(chd));
    }

    [Fact]
    public void PlayStation2IsRecognisedInsideADvdChd()
    {
        var chd = ToChd(WriteBytes(BuildVolume(2048, 0, "PLAYSTATION", Ps2Config), "game.iso"));
        if (chd == null) return;

        Assert.Equal("dvd", Detector.DetectFile(chd).ChdType);
        Assert.Equal("PS2", ChdInspector.GuessPlatform(chd));
    }

    [Fact]
    public void TocWrittenByChdmanUnderAnIsoNameIsRecognisedAndConvertsBack()
    {
        WriteBytes(BuildVolume(2352, 24, "PLAYSTATION", Ps1Config), "Crash.bin");
        var chd = ToChd(WriteCue("Crash.cue", "FILE \"Crash.bin\" BINARY", "  TRACK 01 MODE2/2352", "    INDEX 01 00:00:00"));
        if (chd == null) return;

        // What "extract to ISO" used to produce for a CD: a cdrdao TOC named .iso, plus a BIN
        Directory.CreateDirectory(InTmp("toc"));
        var fakeIso = InTmp("toc", "Crash.iso");
        var extract = OpenRom.Core.Internal.ProcessRunner.Run(
            AppConfig.GetToolPath("chdman"), ["extractcd", "-i", chd, "-o", fakeIso]);
        Assert.Equal(0, extract.ExitCode);
        Assert.StartsWith("CD_ROM", File.ReadAllText(fakeIso));

        var info = Detector.DetectFile(fakeIso);
        Assert.Equal("TOC", info.Format);
        Assert.Equal("PS1", info.Platform);
        Assert.Equal(["CHD"], info.ValidTargets);
        Assert.Equal(new FileInfo(InTmp("toc", "Crash.bin")).Length, info.SizeBytes);

        var job = new ConversionJob { FilePath = fakeIso, OutputDir = InTmp("again"), TargetFormat = "CHD" };
        Directory.CreateDirectory(job.OutputDir);
        Assert.True(new Converter().Convert(job), job.Error);

        Assert.Equal("PS1", ChdInspector.GuessPlatform(InTmp("again", "Crash.chd")));
        // The renamed copy handed to chdman is gone
        Assert.Equal(["Crash.bin", "Crash.iso"], Directory.GetFiles(InTmp("toc")).Select(Path.GetFileName).Order());
    }

    [Fact]
    public void CdChdAskedAsIsoComesBackAsBinCue()
    {
        WriteBytes(BuildVolume(2352, 24, "PLAYSTATION", Ps1Config), "Crash.bin");
        var chd = ToChd(WriteCue("Crash.cue", "FILE \"Crash.bin\" BINARY", "  TRACK 01 MODE2/2352", "    INDEX 01 00:00:00"));
        if (chd == null) return;

        var job = new ConversionJob { FilePath = chd, OutputDir = InTmp("out"), TargetFormat = "ISO" };
        Directory.CreateDirectory(job.OutputDir);
        Assert.True(new Converter().Convert(job), job.Error);

        Assert.Equal(["Crash.bin", "Crash.cue"], Directory.GetFiles(InTmp("out")).Select(Path.GetFileName).Order());
        Assert.Equal(File.ReadAllBytes(InTmp("Crash.bin")), File.ReadAllBytes(InTmp("out", "Crash.bin")));
    }

    [Theory]
    [InlineData("CD_ROM\n\n// Track 1\nTRACK MODE1_RAW\nDATAFILE \"a.bin\"\n", true)]
    [InlineData("// made by hand\n\nCD_ROM_XA\nTRACK MODE2_RAW\n", true)]
    [InlineData("FILE \"a.bin\" BINARY\n  TRACK 01 MODE1/2352\n", false)]
    [InlineData("CD_ROMANCE is not a header\n", false)]
    public void TocIsRecognisedByItsContent(string text, bool expected) =>
        Assert.Equal(expected, TocSheet.IsToc(WriteText(text, "sheet.iso")));

    [Fact]
    public void TocTracksCarryFileAndByteOffset()
    {
        var toc = WriteText(
            """
            CD_ROM

            // Track 1
            TRACK AUDIO
            ZERO AUDIO 00:02:00
            DATAFILE "Game.bin" 19:42:00 // length in bytes: 208504800
            START 00:02:00

            // Track 2
            TRACK MODE2_RAW
            DATAFILE "Game.bin" #208504800 04:11:00
            """,
            "Game.toc");

        var tracks = TocSheet.Parse(toc);

        Assert.Equal(2, tracks.Count);
        Assert.True(tracks[0].IsAudio);
        Assert.Equal(88650, tracks[0].Frames);
        Assert.False(tracks[0].Swap);
        Assert.Equal(new TocTrack("MODE2_RAW", InTmp("Game.bin"), 208504800, 18825), tracks[1]);
    }

    /// <summary>
    /// Hidden data area of a CD-i Ready disc as an audio rip captures it: Mode 2 sectors left
    /// scrambled (ECMA-130 Annex B), optionally with the two bytes of each sample swapped.
    /// </summary>
    private static byte[] ScrambledCdiSectors(bool swapBytes)
    {
        var image = new byte[32 * 2352];
        for (var lba = 0; lba < 32; lba++)
        {
            var sector = image.AsSpan(lba * 2352, 2352);
            sector[1..11].Fill(0xFF);
            sector[13] = 0x02; // 00:02:00 onwards
            sector[14] = (byte)lba;
            sector[15] = 0x02; // Mode 2
        }
        var label = image.AsSpan(16 * 2352 + 24);
        label[0] = 0x01;
        "CD-I "u8.CopyTo(label[1..]);

        // Scrambling: 15-bit shift register x^15 + x + 1 preset to 1, over bytes 12..2351
        for (var lba = 0; lba < 32; lba++)
        {
            var register = 1;
            for (var i = 12; i < 2352; i++)
            {
                var value = 0;
                for (var bit = 0; bit < 8; bit++)
                {
                    value |= (register & 1) << bit;
                    register = (register >> 1) | (((register ^ (register >> 1)) & 1) << 14);
                }
                image[lba * 2352 + i] ^= (byte)value;
            }
        }

        if (swapBytes)
        {
            for (var i = 0; i < image.Length; i += 2) (image[i], image[i + 1]) = (image[i + 1], image[i]);
        }
        return image;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CdiReadyDiscIsRecognisedThroughItsScrambledDataArea(bool swapBytes)
    {
        var hidden = ScrambledCdiSectors(swapBytes);
        // The first sector must really be scrambled: 00 02 00 02 becomes 01 82 00 62
        Assert.Equal(swapBytes ? [0x82, 0x01, 0x62, 0x00] : new byte[] { 0x01, 0x82, 0x00, 0x62 }, hidden[12..16]);

        var music = new byte[300 * 2352];
        new Random(3).NextBytes(music);
        var bin = WriteBytes([.. hidden, .. music], "Apprentice.bin");
        Assert.Equal("CD-i", Detector.DetectFile(bin).Platform);

        // Described as audio only, by a CUE sheet or by a TOC named ".iso"
        var cue = WriteCue("Apprentice.cue", "FILE \"Apprentice.bin\" BINARY", "  TRACK 01 AUDIO", "    INDEX 01 00:00:00");
        Assert.Equal("CD-i", Detector.DetectFile(cue).Platform);

        var toc = WriteText("CD_ROM\n\n// Track 1\nTRACK AUDIO\nDATAFILE \"Apprentice.bin\" 00:04:32\n", "other", "Apprentice.iso");
        File.Copy(bin, InTmp("other", "Apprentice.bin"));
        var info = Detector.DetectFile(toc);
        Assert.Equal("TOC", info.Format);
        Assert.Equal("CD-i", info.Platform);
    }

    [Fact]
    public void CdiReadyDiscIsRecognisedInsideAChd()
    {
        byte[] image = [.. ScrambledCdiSectors(swapBytes: true), .. new byte[300 * 2352]];
        WriteBytes(image, "Ready.bin");
        var chd = ToChd(WriteCue("Ready.cue", "FILE \"Ready.bin\" BINARY", "  TRACK 01 AUDIO", "    INDEX 01 00:00:00"));
        if (chd == null) return;

        Assert.Equal("CD-i", ChdInspector.GuessPlatform(chd));
    }

    /// <summary>300 audio frames, then raw Mode 1 sectors numbered from <paramref name="firstAddress"/>.</summary>
    private string WriteTocDisc(string folder, int firstAddress, int dataFrames)
    {
        var image = new byte[(300 + dataFrames) * 2352];
        for (var i = 0; i < dataFrames; i++)
        {
            var sector = image.AsSpan((300 + i) * 2352, 2352);
            var msf = firstAddress + i + 150;
            sector[1..11].Fill(0xFF);
            sector[12] = (byte)(msf / 4500 / 10 * 16 + msf / 4500 % 10);
            sector[13] = (byte)(msf / 75 % 60 / 10 * 16 + msf / 75 % 60 % 10);
            sector[14] = (byte)(msf % 75 / 10 * 16 + msf % 75 % 10);
            sector[15] = 0x01;
        }
        WriteBytes(image, folder, "disc.bin");
        return WriteText(
            "CD_ROM\n\n// Track 1\nTRACK AUDIO\nDATAFILE \"disc.bin\" 00:04:00\n\n// Track 2\nTRACK MODE1_RAW\n" +
            $"ZERO MODE1_RAW 00:02:00\nDATAFILE \"disc.bin\" #705600 00:{dataFrames / 75:00}:{dataFrames % 75:00}\nSTART 00:02:00\n",
            folder, "disc.toc");
    }

    [Fact]
    public void TocPregapAlreadyInTheBinIsNotCountedTwice()
    {
        // The data file starts with the 150 pregap sectors the TOC also declares as "ZERO"
        var toc = WriteTocDisc("twice", firstAddress: 300, dataFrames: 170);
        var repaired = TocSheet.Repair(toc);
        Assert.NotNull(repaired);
        Assert.Contains("DATAFILE \"disc.bin\" #1058400 00:00:20", repaired);
        Assert.Contains("START 00:02:00", repaired);
        Assert.Equal(1058400, TocSheet.Parse(toc)[1].Offset);

        // A correct TOC: the file holds the track from its index 01 only
        var fine = WriteTocDisc("fine", firstAddress: 450, dataFrames: 170);
        Assert.Null(TocSheet.Repair(fine));
        Assert.Equal(705600, TocSheet.Parse(fine)[1].Offset);
    }

    [Fact]
    public void UnrecognisedChdGivesNoPlatform()
    {
        var chd = ToChd(WriteBytes(new byte[64 * 2048], "blank.iso"), media: "dvd");
        if (chd == null) return;

        Assert.Null(ChdInspector.GuessPlatform(chd));
    }

    [Fact]
    public void PcEngineDiscWithSyncedSectorsStaysPcEngine()
    {
        var data = PcFxDataTrack(300);
        data.AsSpan(0x10, 16).Clear();
        "PC Engine CD-ROM SYSTEM"u8.CopyTo(data.AsSpan(2352 + 0x10 + 0x20));
        var audio = new byte[900 * 2352];
        new Random(8).NextBytes(audio);

        Assert.Equal("PC-Engine CD", Detector.DetectFile(WriteBytes([.. audio, .. data, .. audio], "Rondo.bin")).Platform);
    }

    [Fact]
    public void AnyTrackOfAMultiBinSetIsIdentifiedThroughItsCue()
    {
        WriteBytes(new byte[75 * 2352], "sub", "Game (Track 1).bin");
        WriteBytes(PcFxDataTrack(), "sub", "Game (Track 2).bin");
        WriteBytes(new byte[75 * 2352], "sub", "Game (Track 3).bin");
        WriteCue(
            "sub/Game.cue",
            "FILE \"Game (Track 1).bin\" BINARY",
            "  TRACK 01 AUDIO",
            "    INDEX 01 00:00:00",
            "FILE \"Game (Track 2).bin\" BINARY",
            "  TRACK 02 MODE1/2352",
            "    INDEX 01 00:00:00",
            "FILE \"Game (Track 3).bin\" BINARY",
            "  TRACK 03 AUDIO",
            "    INDEX 01 00:00:00");

        // The audio tracks carry no signature themselves: the CUE listing them leads to the data track
        Assert.Equal("PC-FX", Detector.DetectFile(InTmp("sub", "Game (Track 1).bin")).Platform);
        Assert.Equal("PC-FX", Detector.DetectFile(InTmp("sub", "Game (Track 2).bin")).Platform);
        Assert.Equal("PC-FX", Detector.DetectFile(InTmp("sub", "Game (Track 3).bin")).Platform);
    }

    [Fact]
    public void AudioOnlyBinStaysUnknown()
    {
        var audio = new byte[300 * 2352];
        new Random(6).NextBytes(audio);
        Assert.Equal("UNKNOWN", Detector.DetectFile(WriteBytes(audio, "music.bin")).Platform);
    }

    [Theory]
    [InlineData("CD-I ", 16 * 2048 + 1, "CD-i")]
    [InlineData("PC-FX:Hu_CD-ROM ", 0, "PC-FX")]
    public void CdiAndPcFxIsosAreConvertedAsCd(string magic, int offset, string platform)
    {
        var image = new byte[32 * 2048];
        Encoding.ASCII.GetBytes(magic).CopyTo(image, offset);
        var iso = WriteBytes(image, "game.iso");
        Assert.Equal(platform, Detector.DetectFile(iso).Platform);

        // Reaching the tool means the media type was settled without asking
        AppConfig.SaveConfig(new Dictionary<string, string> { ["chdman"] = InTmp("fake_chdman.exe") });
        WriteText("not an executable", "fake_chdman.exe");
        var logs = new List<string>();
        new Converter(logs.Add).Convert(new ConversionJob { FilePath = iso, OutputDir = TmpDir, TargetFormat = "CHD" });
        Assert.Contains(logs, l => l.Contains("cmd:") && l.Contains("fake_chdman.exe createcd"));
    }

    [Fact]
    public void PcEngineCookedDataTrackIsRecognised() =>
        Assert.Equal(
            "PC-Engine CD",
            Detector.DetectFile(WriteBytes(PcEngineDataTrack(2048, 0), "track02.iso")).Platform);
}
