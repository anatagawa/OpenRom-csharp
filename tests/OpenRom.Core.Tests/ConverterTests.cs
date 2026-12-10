using OpenRom.Core;

namespace OpenRom.Core.Tests;

public class ConverterTests : TempDirTest
{
    private static void UseTool(string tool, string path) =>
        AppConfig.SaveConfig(new Dictionary<string, string> { [tool] = path });

    private ConversionJob Job(string file, string target, string? media = null, string? platform = null, string? codec = null) =>
        new()
        {
            FilePath = file,
            OutputDir = TmpDir,
            TargetFormat = target,
            Media = media,
            ForcePlatform = platform,
            AudioCodec = codec,
        };

    [Fact]
    public void MissingToolPreflightCheck()
    {
        var dummy = WriteBytes(new byte[100], "dummy.cci");
        UseTool("xgdtool", InTmp("missing_XGDTool"));

        var job = Job(dummy, "ISO");
        Assert.False(new Converter().Convert(job));
        Assert.Equal("Failed", job.Status);
        Assert.Contains("Tool not found", job.Error);
        Assert.Contains("missing from the assets folder", job.Error);
    }

    [Fact]
    public void UnknownIsoWithoutMediaFailsSafely()
    {
        var job = Job(WriteBytes(new byte[2048], "unidentified.iso"), "CHD");

        Assert.False(new Converter().Convert(job));
        Assert.Equal("Failed", job.Status);
        Assert.Equal(
            "Unsupported or ambiguous media type for platform 'UNKNOWN'. Please specify --media cd or --media dvd.",
            job.Error);
    }

    [Theory]
    [InlineData("cd", "createcd")]
    [InlineData("dvd", "createdvd")]
    public void UnknownIsoWithMediaOverrideRoutesCorrectly(string media, string expectedSubCommand)
    {
        var iso = WriteBytes(new byte[2048], "unidentified.iso");
        WriteText("not an executable", "fake_chdman.exe");
        UseTool("chdman", InTmp("fake_chdman.exe"));

        var logs = new List<string>();
        var job = Job(iso, "CHD", media: media);
        new Converter(logs.Add).Convert(job);

        Assert.Contains(logs, l => l.Contains("cmd:") && l.Contains($"fake_chdman.exe {expectedSubCommand} -i"));
        Assert.StartsWith("Tool failed", job.Error);
    }

    [Fact]
    public void UnmappedCustomPlatformWithoutMediaFailsSafely()
    {
        var job = Job(WriteBytes(new byte[2048], "custom.iso"), "CHD", platform: "CustomConsoleX");

        Assert.False(new Converter().Convert(job));
        Assert.Equal(
            "Unsupported or ambiguous media type for platform 'CustomConsoleX'. Please specify --media cd or --media dvd.",
            job.Error);
    }

    [Fact]
    public void UnmappedCustomPlatformWithMediaOverrideReachesTool()
    {
        var iso = WriteBytes(new byte[2048], "custom.iso");
        UseTool("chdman", InTmp("missing_chdman"));

        var job = Job(iso, "CHD", media: "cd", platform: "CustomConsoleX");
        new Converter().Convert(job);

        Assert.Contains("Tool not found", job.Error);
    }

    [Theory]
    [InlineData("flac", "--compression cdlz,cdfl")]
    [InlineData("compat", "--compression cdzl")]
    [InlineData("vorbis", "--compression cdzl")] // value saved by older versions
    [InlineData(null, "--compression cdlz")]
    public void ChdAudioCodec(string? codec, string expected)
    {
        var cue = WriteText("FILE \"game.bin\" BINARY\n  TRACK 01 MODE1/2352\n    INDEX 01 00:00:00", "game.cue");
        WriteBytes(new byte[100], "game.bin");
        WriteText("not an executable", "mock_chdman.exe");
        UseTool("chdman", InTmp("mock_chdman.exe"));

        var logs = new List<string>();
        new Converter(logs.Add).Convert(Job(cue, "CHD", codec: codec));

        Assert.EndsWith(expected, logs.First(l => l.Contains("cmd:")));
    }

    [Fact]
    public void BinWithoutCueGetsTemporaryAutoCue()
    {
        var sector = new byte[2352];
        new byte[] { 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00 }.CopyTo(sector, 0);
        sector[15] = 1;
        var bin = WriteBytes(sector, "lonely.bin");
        WriteText("not an executable", "mock_chdman.exe");
        UseTool("chdman", InTmp("mock_chdman.exe"));

        var logs = new List<string>();
        new Converter(logs.Add).Convert(Job(bin, "CHD"));

        Assert.Contains(logs, l => l.Contains("[AUTO-CUE] Detected BIN mode: MODE1/2352"));
        Assert.Contains(logs, l => l.Contains("cmd:") && l.Contains("lonely_auto.cue"));
        Assert.False(File.Exists(InTmp("lonely_auto.cue")));
    }

    [Fact]
    public void RejectsUnsupportedTarget()
    {
        var job = Job(WriteBytes(new byte[16], "disc.cue"), "CSO");

        Assert.False(new Converter().Convert(job));
        Assert.Equal("Cannot convert CUE → CSO. Supported targets for CUE: CHD", job.Error);
    }

    [Fact]
    public void RunsToolAndReportsLiveProgress()
    {
        // A batch file stands in for chdman
        UseTool("chdman", WriteText("@echo off\r\necho Compressing, 50.0%% complete\r\nexit /b 0\r\n", "fake_chdman.cmd"));
        var cue = WriteText("FILE \"game.bin\" BINARY", "game.cue");

        var progress = new List<double>();
        var logs = new List<string>();
        var job = Job(cue, "CHD");
        var ok = new Converter(logs.Add, (_, pct) => progress.Add(pct)).Convert(job);

        Assert.True(ok, job.Error);
        Assert.Equal("Done", job.Status);
        Assert.Equal([50.0, 100.0], progress);
        Assert.Contains(logs, l => l.Contains("Compressing, 50.0% complete"));
    }

    [Fact]
    public void ToolFailureCarriesExitCodeAndLastLine()
    {
        UseTool("chdman", WriteText("@echo off\r\necho boom 1>&2\r\nexit /b 3\r\n", "fake_chdman.cmd"));
        var job = Job(WriteText("FILE \"game.bin\" BINARY", "game.cue"), "CHD");

        Assert.False(new Converter().Convert(job));
        Assert.Equal("Failed", job.Status);
        Assert.Equal("Process failed (code 3): boom", job.Error);
    }

    [Fact]
    public async Task StopKillsRunningTool()
    {
        UseTool("chdman", WriteText("@echo off\r\nping -n 30 127.0.0.1 > nul\r\n", "slow_chdman.cmd"));
        var job = Job(WriteText("FILE \"game.bin\" BINARY", "game.cue"), "CHD");

        var converter = new Converter();
        var started = DateTime.UtcNow;
        var task = Task.Run(() => converter.Convert(job));
        await Task.Delay(500);
        converter.Stop();

        Assert.False(await task);
        Assert.Equal("Process terminated by user", job.Error);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(15));
    }

    [Theory]
    [InlineData("Compressing, 42.5% complete... (ratio=61.2%)", 42.5)]
    [InlineData("progress 7%", 7.0)]
    [InlineData("Wrote 50 of 200 bytes", 25.0)]
    [InlineData("CPU usage 80%", null)]
    [InlineData("nothing to see", null)]
    public void ParseProgress(string line, double? expected) =>
        Assert.Equal(expected, Converter.ParseProgress(line));
}
