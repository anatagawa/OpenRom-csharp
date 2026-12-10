// OpenROM — Universal ROM Compression Suite | GPL v3
//
// Lossy pre-processing of CD audio for smaller CHD files.
//
// The bit-depth reduction rule and the noise shaping are a port of FSLAC, the constrained-VBR
// ("semi-lossless") mode Christian Helmrich added to libFLAC's stream_encoder.c:
//
//   libFLAC - Free Lossless Audio Codec library
//   Copyright (C) 2000-2009  Josh Coalson
//   Copyright (C) 2011-2016  Xiph.Org Foundation
//   Copyright (C) 2016  Christian Helmrich (semilossy part)
//
//   Redistribution and use in source and binary forms, with or without modification, are
//   permitted provided that the following conditions are met:
//   - Redistributions of source code must retain the above copyright notice, this list of
//     conditions and the following disclaimer.
//   - Redistributions in binary form must reproduce the above copyright notice, this list of
//     conditions and the following disclaimer in the documentation and/or other materials
//     provided with the distribution.
//   - Neither the name of the Xiph.org Foundation nor the names of its contributors may be used
//     to endorse or promote products derived from this software without specific prior written
//     permission.
//
//   THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND ANY EXPRESS
//   OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES OF
//   MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE
//   FOUNDATION OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL,
//   EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE
//   GOODS OR SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED
//   AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING
//   NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED
//   OF THE POSSIBILITY OF SUCH DAMAGE.

using System.Numerics;
using System.Runtime.InteropServices;

namespace OpenRom.Core;

/// <summary>
/// Caps the bit rate of CD audio tracks the way FSLAC does. Blocks that would cost FLAC many
/// bits (loud, complex passages, where masking is strongest) are requantized to a lower bit
/// depth with noise shaping; easy blocks are left bit-exact. The result is ordinary 16-bit
/// audio whose cleared low bits chdman's FLAC codec drops for free, so any player reading FLAC
/// CHDs plays it. Data tracks are never modified. This is not reversible.
/// </summary>
public static class LossyAudio
{
    private const int SectorSize = 2352;

    /// <summary>
    /// chdman compresses CD audio in FLAC blocks of two sectors (1176 samples), aligned to the
    /// start of each track. Working on the same blocks lets FLAC see the cleared bits.
    /// </summary>
    private const int SectorsPerBlock = 2;

    private const int MaxFixedOrder = 4;
    private const int LpcOrder = 12;

    /// <summary>
    /// FSLAC's "external rate parameter": about how many bits of prediction residual a sample
    /// keeps (log2 scale). In libFLAC it follows the compression level; 1 lands near 400 kbit/s
    /// on dense music, which matches the files of the chdman build this mode is modelled on. One more doubles the residual kept and adds roughly 90 kbit/s.
    /// </summary>
    public static int RateParameter { get; set; } = DefaultRateParameter;

    public const int DefaultRateParameter = 1;

    private static ReadOnlySpan<byte> SectorSync =>
        [0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00];

    /// <param name="CuePath">CUE sheet to give chdman instead of the original.</param>
    /// <param name="WorkDirectory">Temporary folder to delete once the CHD is written.</param>
    /// <param name="AudioSeconds">Duration of the audio that was processed.</param>
    /// <param name="AverageBitsRemoved">Mean number of low bits cleared per block (0 = untouched).</param>
    public sealed record Prepared(string CuePath, string WorkDirectory, double AudioSeconds, double AverageBitsRemoved);

    /// <summary>
    /// Builds, in <paramref name="workDirectory"/>, a copy of the disc image whose audio tracks
    /// went through <see cref="Process"/>, described by a CUE sheet identical to the original.
    /// </summary>
    /// <returns>Null when the image has no audio track to process or cannot be handled.</returns>
    public static Prepared? Prepare(
        string cuePath,
        string workDirectory,
        Action<string>? log = null,
        Action<double>? onProgress = null)
    {
        if (TocSheet.IsToc(cuePath)) return PrepareToc(cuePath, workDirectory, onProgress);

        var tracks = BinMerger.ParseCue(cuePath);
        if (!tracks.Any(IsAudio)) return null;

        // Audio areas of each file: from a track's first index to the next track (or the end)
        var files = new List<(string Path, List<(long Start, long End, bool BigEndian)> AudioRanges)>();
        foreach (var group in tracks.Where(t => t.File != null).GroupBy(t => t.File!, StringComparer.OrdinalIgnoreCase))
        {
            if (!File.Exists(group.Key)) return null;
            var length = new FileInfo(group.Key).Length;
            var inFile = group.ToList();
            var ranges = new List<(long, long, bool)>();

            if (inFile.Any(IsAudio))
            {
                // Offsets in the CUE count 2352-byte sectors only when every track of the file is raw
                if (inFile.Any(t => !IsAudio(t) && !t.Mode.Contains("2352")))
                {
                    log?.Invoke($"[LOSSY] {Path.GetFileName(group.Key)} mixes sector sizes: audio left untouched.");
                    return null;
                }

                for (var i = 0; i < inFile.Count; i++)
                {
                    if (!IsAudio(inFile[i])) continue;
                    var start = StartSector(inFile[i]) * SectorSize;
                    var end = i + 1 < inFile.Count ? StartSector(inFile[i + 1]) * SectorSize : length;
                    end = Math.Min(end, length) / SectorSize * SectorSize;
                    if (end > start) ranges.Add((start, end, false));
                }
            }
            files.Add((group.Key, ranges));
        }

        return Reduce(files, cuePath, workDirectory, onProgress);
    }

    /// <summary>Same for a cdrdao TOC, whose audio is big-endian unless a track says SWAP.</summary>
    private static Prepared? PrepareToc(string tocPath, string workDirectory, Action<double>? onProgress)
    {
        var tracks = TocSheet.Parse(tocPath).Where(t => t.File != null).ToList();
        if (!tracks.Any(t => t.IsAudio)) return null;

        var files = new List<(string Path, List<(long Start, long End, bool BigEndian)> AudioRanges)>();
        foreach (var group in tracks.GroupBy(t => t.File!, StringComparer.OrdinalIgnoreCase))
        {
            if (!File.Exists(group.Key)) return null;
            var length = new FileInfo(group.Key).Length;
            var ranges = new List<(long, long, bool)>();

            foreach (var track in group.Where(t => t.IsAudio))
            {
                var end = track.Frames is { } frames ? Math.Min(length, track.Offset + frames * SectorSize) : length;
                end = track.Offset + (end - track.Offset) / SectorSize * SectorSize;
                if (end > track.Offset) ranges.Add((track.Offset, end, !track.Swap));
            }
            files.Add((group.Key, ranges));
        }

        return Reduce(files, tocPath, workDirectory, onProgress);
    }

    private static Prepared? Reduce(
        List<(string Path, List<(long Start, long End, bool BigEndian)> AudioRanges)> files,
        string sheetPath,
        string workDirectory,
        Action<double>? onProgress)
    {
        var totalAudio = files.Sum(f => f.AudioRanges.Sum(r => r.End - r.Start));
        if (totalAudio == 0) return null;

        Directory.CreateDirectory(workDirectory);
        long done = 0;
        long bitsRemoved = 0;
        long blocks = 0;

        foreach (var (path, ranges) in files)
        {
            var copy = Path.Combine(workDirectory, Path.GetFileName(path));
            if (ranges.Count == 0)
            {
                // Untouched file: chdman only needs to find it next to the CUE sheet
                if (!CreateHardLink(copy, path, IntPtr.Zero)) File.Copy(path, copy, overwrite: true);
                continue;
            }

            File.Copy(path, copy, overwrite: true);
            File.SetAttributes(copy, FileAttributes.Normal);
            using var source = File.OpenRead(path);
            using var target = new FileStream(copy, FileMode.Open, FileAccess.Write);

            const int chunkBytes = 512 * SectorsPerBlock * SectorSize;
            foreach (var (start, end, bigEndian) in ranges)
            {
                // The rule looks at the previous block: one state per track, in order
                var state = new State();
                for (var position = start; position < end; position += chunkBytes)
                {
                    var buffer = new byte[Math.Min(chunkBytes, end - position)];
                    source.Position = position;
                    source.ReadExactly(buffer);

                    if (bigEndian) SwapSamples(buffer);
                    foreach (var bits in Process(buffer, state))
                    {
                        bitsRemoved += bits;
                        blocks++;
                    }
                    if (bigEndian) SwapSamples(buffer);

                    target.Position = position;
                    target.Write(buffer);
                    done += buffer.Length;
                    onProgress?.Invoke(Math.Min(100.0, done * 100.0 / totalAudio));
                }
            }
        }

        var workCue = Path.Combine(workDirectory, Path.GetFileName(sheetPath));
        File.Copy(sheetPath, workCue, overwrite: true);
        onProgress?.Invoke(100.0);

        return new Prepared(
            workCue,
            workDirectory,
            totalAudio / (double)(SectorSize * 75),
            blocks > 0 ? bitsRemoved / (double)blocks : 0);
    }

    private static void SwapSamples(byte[] pcm)
    {
        for (var i = 0; i + 1 < pcm.Length; i += 2) (pcm[i], pcm[i + 1]) = (pcm[i + 1], pcm[i]);
    }

    private static bool IsAudio(CueTrack track) => track.Mode.Equals("AUDIO", StringComparison.OrdinalIgnoreCase);

    private static long StartSector(CueTrack track)
    {
        var index = track.Indexes.OrderBy(i => i.Number).FirstOrDefault();
        if (index == null) return 0;
        var parts = index.Msf.Split(':');
        return (int.Parse(parts[0]) * 60 + int.Parse(parts[1])) * 75 + int.Parse(parts[2]);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLink(string newFileName, string existingFileName, IntPtr securityAttributes);

    // ---- FSLAC ----

    /// <summary>What the rule remembers from one block to the next, per channel.</summary>
    public sealed class State
    {
        // FSLAC starts from minus the rate parameter, which holds back the very first block
        internal readonly int[] LastReduction = [-RateParameter, -RateParameter];
    }

    /// <summary>
    /// Processes raw CD audio (16-bit little-endian stereo) in place, in blocks of two sectors.
    /// Sectors carrying a data sync pattern are left alone.
    /// </summary>
    /// <param name="state">Carried across consecutive calls on the same track; null starts afresh.</param>
    /// <returns>For each block, the number of low bits cleared (the larger of the two channels).</returns>
    public static int[] Process(byte[] pcm, State? state = null)
    {
        state ??= new State();
        var blockBytes = SectorsPerBlock * SectorSize;
        var length = pcm.Length / SectorSize * SectorSize;
        var removed = new int[(length + blockBytes - 1) / blockBytes];

        var left = new int[blockBytes / 4];
        var right = new int[blockBytes / 4];

        for (var block = 0; block < removed.Length; block++)
        {
            var byteStart = block * blockBytes;
            var byteCount = Math.Min(blockBytes, length - byteStart);

            var hasData = false;
            for (var sector = byteStart; sector < byteStart + byteCount; sector += SectorSize)
            {
                hasData |= pcm.AsSpan(sector, SectorSync.Length).SequenceEqual(SectorSync);
            }
            if (hasData)
            {
                state.LastReduction[0] = state.LastReduction[1] = short.MinValue;
                continue;
            }

            var samples = MemoryMarshal.Cast<byte, short>(pcm.AsSpan(byteStart, byteCount));
            var count = samples.Length / 2;
            for (var i = 0; i < count; i++)
            {
                left[i] = samples[2 * i];
                right[i] = samples[2 * i + 1];
            }

            var leftWasted = ShiftOutWastedBits(left, count);
            var rightWasted = ShiftOutWastedBits(right, count);

            // Channels of very different levels get less reduction, split 2:1 between them
            var stereoLevel = StereoLevel(left, right, count);
            var leftBits = Reduce(left, count, 16 - leftWasted, leftWasted, stereoLevel * 2 / 3, ref state.LastReduction[0]);
            var rightBits = Reduce(right, count, 16 - rightWasted, rightWasted, (stereoLevel * 2 + 1) / 3, ref state.LastReduction[1]);

            if (leftBits > 0 || rightBits > 0)
            {
                for (var i = 0; i < count; i++)
                {
                    samples[2 * i] = (short)(left[i] << (leftWasted + leftBits));
                    samples[2 * i + 1] = (short)(right[i] << (rightWasted + rightBits));
                }
                removed[block] = Math.Max(leftBits, rightBits);
            }
        }

        return removed;
    }

    private static int ILog2(uint value) => BitOperations.Log2(value);

    /// <summary>Removes the zero bits every sample of the block ends with, as FLAC does.</summary>
    private static int ShiftOutWastedBits(int[] signal, int count)
    {
        var all = 0;
        for (var i = 0; i < count; i++) all |= signal[i];
        if (all == 0) return 0;

        var wasted = BitOperations.TrailingZeroCount(all);
        if (wasted > 0)
        {
            for (var i = 0; i < count; i++) signal[i] >>= wasted;
        }
        return wasted;
    }

    /// <summary>
    /// Residual of the best fixed (polynomial) predictor of order 0 to 4, as chosen by libFLAC's
    /// FLAC__fixed_compute_best_predictor on <paramref name="count"/> samples from <paramref name="start"/>.
    /// </summary>
    /// <returns>The sum of the absolute residual from sample <c>order</c> to the end.</returns>
    private static uint FixedResidualSum(int[] signal, int count)
    {
        if (count <= MaxFixedOrder) return 0;

        // Total error of each order over samples 4..count-1
        Span<ulong> errors = stackalloc ulong[MaxFixedOrder + 1];
        for (var i = MaxFixedOrder; i < count; i++)
        {
            long e0 = signal[i];
            long e1 = e0 - signal[i - 1];
            long e2 = e1 - (signal[i - 1] - signal[i - 2]);
            long e3 = e2 - (signal[i - 1] - 2L * signal[i - 2] + signal[i - 3]);
            long e4 = e3 - (signal[i - 1] - 3L * signal[i - 2] + 3L * signal[i - 3] - signal[i - 4]);
            errors[0] += (ulong)Math.Abs(e0);
            errors[1] += (ulong)Math.Abs(e1);
            errors[2] += (ulong)Math.Abs(e2);
            errors[3] += (ulong)Math.Abs(e3);
            errors[4] += (ulong)Math.Abs(e4);
        }

        var order = 0;
        for (var k = 1; k <= MaxFixedOrder; k++)
        {
            if (errors[k] < errors[order]) order = k;
        }

        ulong sum = 0;
        for (var i = order; i < count; i++)
        {
            long residual = order switch
            {
                0 => signal[i],
                1 => (long)signal[i] - signal[i - 1],
                2 => (long)signal[i] - 2L * signal[i - 1] + signal[i - 2],
                3 => (long)signal[i] - 3L * signal[i - 1] + 3L * signal[i - 2] - signal[i - 3],
                _ => (long)signal[i] - 4L * signal[i - 1] + 6L * signal[i - 2] - 4L * signal[i - 3] + signal[i - 4],
            };
            sum += (ulong)Math.Abs(residual);
        }
        return (uint)Math.Min(sum, uint.MaxValue / 8);
    }

    private static int StereoLevel(int[] left, int[] right, int count)
    {
        var sumLeft = 1 + FixedResidualSum(left, count);
        var sumRight = 1 + FixedResidualSum(right, count);
        var level = ILog2(sumLeft > sumRight ? sumLeft / sumRight : sumRight / sumLeft);
        return Math.Min(level, 6 + RateParameter);
    }

    /// <summary>
    /// Decides how many low bits one channel of a block can lose and requantizes it in place
    /// (the samples are left shifted down by that many bits).
    /// </summary>
    /// <param name="bitsPerSample">Depth of the block once its wasted bits are gone.</param>
    /// <returns>The number of bits removed (0 = block untouched).</returns>
    private static int Reduce(int[] signal, int count, int bitsPerSample, int wastedBits, int stereoLevel, ref int lastReduction)
    {
        if (count <= LpcOrder * 2)
        {
            lastReduction = short.MinValue;
            return 0;
        }

        Span<double> coefficients = stackalloc double[LpcOrder];
        if (!ComputeLpc(signal, count, coefficients))
        {
            // Silent or constant block: FLAC stores it without prediction, the rule does not apply.
            // It also holds back the block that follows, which protects an attack after silence.
            lastReduction = short.MinValue;
            return 0;
        }

        // How hard the block is to predict, taken from its easiest quarter so that a loud
        // event in one part does not license noise in the quiet rest
        var residualSamples = count - LpcOrder;
        var quarter = residualSamples >> 2;
        Span<double> sums = stackalloc double[4];
        ReadOnlySpan<int> offsets = [0, quarter, residualSamples >> 1, 3 * residualSamples >> 2];
        for (var q = 0; q < 4; q++)
        {
            for (var i = LpcOrder + offsets[q]; i < LpcOrder + offsets[q] + quarter; i++)
            {
                double prediction = 0;
                for (var k = 0; k < LpcOrder; k++) prediction += coefficients[k] * signal[i - 1 - k];
                sums[q] += Math.Abs(signal[i] - Math.Round(prediction));
            }
        }

        // A first quarter that the simple predictor handles better signals a transient: trust it less
        var firstQuarter = (double)FixedResidualSum(signal, count >> 2);
        if (firstQuarter > 0 && sums[0] > firstQuarter) sums[0] = (7 * firstQuarter + sums[0]) / 8;

        var magnitude = 1 + (uint)Math.Min(Math.Min(Math.Min(sums[0], sums[1]), Math.Min(sums[2], sums[3])), uint.MaxValue / 8) * 3;

        var reduction = ILog2(magnitude) - ILog2((uint)count) - stereoLevel - RateParameter + wastedBits;
        var bits = reduction - wastedBits + Math.Min(lastReduction, 0);
        lastReduction = reduction;

        if (bits <= 0 || bits >= bitsPerSample) return 0;

        // Requantize with dithered rounding and second-order error feedback
        var roundOff = (1 << (bits - 1)) - 1;
        var limit = (1 << (bitsPerSample - bits - 1)) - 1;
        var shape = (256 >> (bits + wastedBits)) - 128;
        var feedback2 = 0;
        var feedback1 = 0;

        for (var i = 0; i < count; i++)
        {
            var shaped = signal[i] + feedback2;
            var quantized = (shaped + roundOff + (i & 1)) >> bits;
            feedback2 = feedback1;
            feedback1 = (shape * ((quantized << bits) - shaped) + 64) >> 7;
            signal[i] = Math.Clamp(quantized, -limit, limit);
        }
        return bits;
    }

    /// <summary>Tukey(0.5)-windowed autocorrelation and Levinson-Durbin recursion.</summary>
    /// <returns>False when the block has no energy to predict.</returns>
    private static bool ComputeLpc(int[] signal, int count, Span<double> coefficients)
    {
        Span<double> autocorrelation = stackalloc double[LpcOrder + 1];
        Span<double> windowed = stackalloc double[count];
        var taper = count / 4; // half of the window's 50 % tapered part, on each side
        for (var i = 0; i < count; i++)
        {
            var w = 1.0;
            if (i < taper) w = 0.5 - 0.5 * Math.Cos(Math.PI * i / taper);
            else if (i >= count - taper) w = 0.5 - 0.5 * Math.Cos(Math.PI * (count - 1 - i) / taper);
            windowed[i] = signal[i] * w;
        }

        for (var lag = 0; lag <= LpcOrder; lag++)
        {
            double sum = 0;
            for (var i = lag; i < count; i++) sum += windowed[i] * windowed[i - lag];
            autocorrelation[lag] = sum;
        }
        if (autocorrelation[0] == 0) return false;

        Span<double> previous = stackalloc double[LpcOrder];
        coefficients.Clear();
        var error = autocorrelation[0];
        for (var i = 0; i < LpcOrder; i++)
        {
            var reflection = autocorrelation[i + 1];
            for (var j = 0; j < i; j++) reflection -= coefficients[j] * autocorrelation[i - j];
            if (error <= 0) break;
            reflection /= error;

            coefficients[..i].CopyTo(previous);
            coefficients[i] = reflection;
            for (var j = 0; j < i; j++) coefficients[j] = previous[j] - reflection * previous[i - 1 - j];
            error *= 1 - reflection * reflection;
        }
        return true;
    }
}
