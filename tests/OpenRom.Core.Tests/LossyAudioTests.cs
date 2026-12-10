using System.Numerics;
using System.Runtime.InteropServices;
using OpenRom.Core;

namespace OpenRom.Core.Tests;

public class LossyAudioTests : TempDirTest
{
    private const int Sector = 2352;
    private const int Block = 2 * Sector;

    /// <summary>Stereo PCM: a tone plus white noise of the given amplitudes.</summary>
    private static byte[] Audio(int sectors, double toneAmplitude, double noiseAmplitude, int seed = 1)
    {
        var rng = new Random(seed);
        var pcm = new byte[sectors * Sector];
        var samples = MemoryMarshal.Cast<byte, short>(pcm.AsSpan());
        for (var i = 0; i < samples.Length / 2; i++)
        {
            var tone = toneAmplitude * Math.Sin(2 * Math.PI * 440 * i / 44100.0);
            for (var channel = 0; channel < 2; channel++)
            {
                var value = tone + noiseAmplitude * (rng.NextDouble() * 2 - 1);
                samples[2 * i + channel] = (short)Math.Clamp(Math.Round(value), short.MinValue, short.MaxValue);
            }
        }
        return pcm;
    }

    private static short[] Samples(byte[] pcm) => MemoryMarshal.Cast<byte, short>(pcm.AsSpan()).ToArray();

    [Fact]
    public void HardToPredictAudioLosesLowBits()
    {
        var original = Audio(40, toneAmplitude: 8000, noiseAmplitude: 300);
        var processed = (byte[])original.Clone();

        var removed = LossyAudio.Process(processed);

        Assert.Equal(20, removed.Length);
        // The first block is held back; the rule then settles
        Assert.All(removed.Skip(1), bits => Assert.InRange(bits, 3, 6));
        Assert.True(removed[0] < removed[1]);

        var before = Samples(original);
        var after = Samples(processed);
        for (var block = 1; block < removed.Length; block++)
        {
            var all = 0;
            for (var i = block * Block / 2; i < (block + 1) * Block / 2; i++)
            {
                all |= (ushort)after[i];
                // Rounding plus the shaped feedback stays within two quantization steps
                Assert.True(Math.Abs(after[i] - before[i]) <= 2 << removed[block], $"sample {i}");
            }
            // FLAC only drops bits that are zero in the whole block
            Assert.True(BitOperations.TrailingZeroCount(all) >= removed[block] - 1, $"block {block}");
        }
    }

    [Fact]
    public void PredictableAudioAndSilenceStayBitExact()
    {
        var tone = Audio(20, toneAmplitude: 12000, noiseAmplitude: 0);
        var toneCopy = (byte[])tone.Clone();
        Assert.All(LossyAudio.Process(toneCopy), bits => Assert.Equal(0, bits));
        Assert.Equal(tone, toneCopy);

        var silence = new byte[20 * Sector];
        Assert.All(LossyAudio.Process(silence), bits => Assert.Equal(0, bits));
        Assert.All(silence, b => Assert.Equal(0, b));
    }

    [Fact]
    public void TheBlockAfterSilenceIsHeldBack()
    {
        // Silence, then loud noise: the attack is where quantization noise would be exposed
        byte[] pcm = [.. new byte[4 * Sector], .. Audio(8, toneAmplitude: 0, noiseAmplitude: 3000)];

        var removed = LossyAudio.Process(pcm);

        Assert.Equal([0, 0, 0], removed[..3]);
        Assert.All(removed[3..], bits => Assert.True(bits > 0));
    }

    [Fact]
    public void LowerRateParameterRemovesMoreBits()
    {
        var original = Audio(40, toneAmplitude: 8000, noiseAmplitude: 300);
        int Total(int rate)
        {
            LossyAudio.RateParameter = rate;
            try
            {
                return LossyAudio.Process((byte[])original.Clone()).Sum();
            }
            finally
            {
                LossyAudio.RateParameter = LossyAudio.DefaultRateParameter;
            }
        }

        Assert.True(Total(1) > Total(2));
        Assert.True(Total(2) > Total(4));
        Assert.Equal(0, Total(8));
    }

    [Fact]
    public void FullScaleAudioDoesNotWrapAround()
    {
        var original = Audio(20, toneAmplitude: 0, noiseAmplitude: 40000); // clipped white noise
        var processed = (byte[])original.Clone();

        var removed = LossyAudio.Process(processed);
        Assert.Contains(removed, bits => bits > 0);

        var before = Samples(original);
        var after = Samples(processed);
        for (var i = 0; i < before.Length; i++)
        {
            // Rounding up from the top of the range must not come back as a negative value
            var step = 2 << removed[i / (Block / 2)];
            Assert.True(Math.Abs(after[i] - before[i]) <= step, $"sample {i}: {before[i]} -> {after[i]}");
        }
    }

    [Fact]
    public void DataSectorsInsideAnAudioAreaAreNeverTouched()
    {
        var pcm = Audio(8, toneAmplitude: 8000, noiseAmplitude: 300);
        // Sector 2 is a data sector: sync pattern, then payload
        pcm.AsSpan(2 * Sector, 12).Clear();
        pcm.AsSpan(2 * Sector + 1, 10).Fill(0xFF);
        var original = (byte[])pcm.Clone();

        var removed = LossyAudio.Process(pcm);

        Assert.Equal(0, removed[1]);
        Assert.Equal(original[(2 * Sector)..(4 * Sector)], pcm[(2 * Sector)..(4 * Sector)]);
        Assert.NotEqual(original[(6 * Sector)..], pcm[(6 * Sector)..]);
    }

    [Fact]
    public void ProcessingInPiecesWithSharedStateEqualsOnePass()
    {
        var original = Audio(40, toneAmplitude: 6000, noiseAmplitude: 500);

        var whole = (byte[])original.Clone();
        LossyAudio.Process(whole);

        var state = new LossyAudio.State();
        var first = original[..(16 * Sector)];
        var second = original[(16 * Sector)..];
        LossyAudio.Process(first, state);
        LossyAudio.Process(second, state);

        byte[] pieces = [.. first, .. second];
        Assert.Equal(whole, pieces);
    }

    private static byte[] DataTrack(int sectors)
    {
        var data = new byte[sectors * Sector];
        var rng = new Random(7);
        for (var sector = 0; sector < sectors; sector++)
        {
            var start = data.AsSpan(sector * Sector, Sector);
            rng.NextBytes(start[16..]);
            start[..12].Clear();
            start[1..11].Fill(0xFF);
            start[15] = 0x01;
        }
        return data;
    }

    /// <summary>Mixed-mode disc: 300 data sectors, then 1200 audio sectors, in one BIN.</summary>
    private string WriteMixedDisc(out byte[] data, out byte[] audio)
    {
        data = DataTrack(300);
        audio = Audio(1200, toneAmplitude: 8000, noiseAmplitude: 300);
        WriteBytes([.. data, .. audio], "disc", "Game.bin");
        return WriteText(
            "FILE \"Game.bin\" BINARY\n  TRACK 01 MODE1/2352\n    INDEX 01 00:00:00\n  TRACK 02 AUDIO\n    INDEX 01 00:04:00\n",
            "disc",
            "Game.cue");
    }

    [Fact]
    public void PrepareCopiesTheImageAndReducesOnlyTheAudioTrack()
    {
        var cue = WriteMixedDisc(out var data, out var audio);
        var progress = new List<double>();

        var prepared = LossyAudio.Prepare(cue, InTmp("work"), onProgress: progress.Add);

        Assert.NotNull(prepared);
        Assert.Equal(InTmp("work", "Game.cue"), prepared.CuePath);
        Assert.Equal(File.ReadAllText(cue), File.ReadAllText(prepared.CuePath));
        Assert.Equal(16.0, prepared.AudioSeconds, precision: 3);
        Assert.InRange(prepared.AverageBitsRemoved, 3, 6);
        Assert.Equal(100.0, progress[^1]);

        var copy = File.ReadAllBytes(InTmp("work", "Game.bin"));
        Assert.Equal(data.Length + audio.Length, copy.Length);
        Assert.Equal(data, copy[..data.Length]);
        Assert.NotEqual(audio, copy[data.Length..]);

        // The original image is not modified
        Assert.Equal(audio, File.ReadAllBytes(InTmp("disc", "Game.bin"))[data.Length..]);
    }

    [Fact]
    public void PrepareReturnsNullWithoutAudioTrack()
    {
        WriteBytes(DataTrack(20), "Data.bin");
        var cue = WriteText("FILE \"Data.bin\" BINARY\n  TRACK 01 MODE1/2352\n    INDEX 01 00:00:00\n", "Data.cue");

        Assert.Null(LossyAudio.Prepare(cue, InTmp("work")));
        Assert.False(Directory.Exists(InTmp("work")));
    }

    [Fact]
    public void LossyChdIsSmallerAndKeepsTheDataTrackIntact()
    {
        // Needs the real chdman, which is not part of the repository
        if (!File.Exists(AppConfig.GetToolPath("chdman"))) return;

        var cue = WriteMixedDisc(out var data, out var audio);
        long Convert(string codec, string folder)
        {
            var job = new ConversionJob { FilePath = cue, OutputDir = InTmp(folder), TargetFormat = "CHD", AudioCodec = codec };
            Directory.CreateDirectory(job.OutputDir);
            Assert.True(new Converter().Convert(job), job.Error);
            // Nothing but the CHD may be left behind
            Assert.Equal(["Game.chd"], Directory.GetFileSystemEntries(job.OutputDir).Select(Path.GetFileName));
            return new FileInfo(InTmp(folder, "Game.chd")).Length;
        }

        var lossless = Convert("flac", "flac");
        var lossy = Convert("lossy", "lossy");
        Assert.True(lossy < lossless * 0.8, $"lossy {lossy} bytes, lossless {lossless} bytes");

        var back = new ConversionJob { FilePath = InTmp("lossy", "Game.chd"), OutputDir = InTmp("back"), TargetFormat = "BIN/CUE" };
        Directory.CreateDirectory(back.OutputDir);
        Assert.True(new Converter().Convert(back), back.Error);

        var extracted = File.ReadAllBytes(InTmp("back", "Game.bin"));
        Assert.Equal(data, extracted[..data.Length]);
        Assert.NotEqual(audio, extracted[data.Length..(data.Length + audio.Length)]);
    }
}
