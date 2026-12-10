// OpenROM — Universal ROM Compression Suite
// C# port of the Dart core by M5 Dev | GPL v3

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using OpenRom.Core.Internal;

namespace OpenRom.Core;

public sealed class ConversionJob
{
    private DetectionResult? _fileInfo;

    public required string FilePath { get; init; }
    public required string OutputDir { get; init; }
    public required string TargetFormat { get; set; }

    /// <summary>Normal | High | Max</summary>
    public string Compression { get; init; } = "Normal";
    public bool Verify { get; init; }
    public string? ForcePlatform { get; init; }

    /// <summary>"cd" or "dvd": overrides the media type guessed from the platform.</summary>
    public string? Media { get; init; }

    /// <summary>
    /// "flac" stores CD images as cdlz + cdfl (lossless FLAC for audio tracks), "compat" as cdzl
    /// only (readable everywhere), "lossy" reduces the precision of the audio tracks first (see
    /// <see cref="LossyAudio"/>, not reversible) for the smallest files; any other value lets
    /// <see cref="Compression"/> pick the codecs.
    /// </summary>
    public string? AudioCodec { get; init; }

    /// <summary>Queued | Converting | Done | Failed</summary>
    public string Status { get; set; } = "Queued";
    public double Progress { get; set; }
    public List<string> LogLines { get; } = [];
    public string? Error { get; set; }
    public List<string> TempFiles { get; } = [];

    public DetectionResult GetFileInfo()
    {
        if (_fileInfo == null)
        {
            _fileInfo = Detector.DetectFile(FilePath);
            if (!string.IsNullOrWhiteSpace(ForcePlatform))
            {
                _fileInfo.Platform = ForcePlatform.Trim();
            }
        }
        return _fileInfo;
    }
}

public sealed partial class Converter
{
    public static readonly IReadOnlyList<string> CdPlatforms =
    [
        "PS1", "Dreamcast", "Saturn", "Sega CD", "PC-Engine CD", "Neo Geo CD", "CD", "3DO", "CD-i", "PC-FX",
    ];

    public static readonly IReadOnlyList<string> DvdPlatforms =
    [
        "PS2", "Xbox", "Xbox 360", "PSP", "GameCube", "Wii", "Wii U", "DVD",
    ];

    public static readonly IReadOnlyDictionary<string, string> ChdCdCompression = new Dictionary<string, string>
    {
        ["Normal"] = "cdlz",
        ["High"] = "cdzs,cdlz",
        ["Max"] = "cdlz,cdzs,flac",
    };

    public static readonly IReadOnlyDictionary<string, string> ChdDvdCompression = new Dictionary<string, string>
    {
        ["Normal"] = "zlib",
        ["High"] = "zstd,zlib,huff",
        ["Max"] = "zstd,zlib,huff,flac",
    };

    private readonly Action<string>? _onLog;
    private readonly Action<ConversionJob, double>? _onProgress;
    private volatile bool _stopped;

    public Converter(Action<string>? onLog = null, Action<ConversionJob, double>? onProgress = null)
    {
        _onLog = onLog;
        _onProgress = onProgress;
    }

    /// <summary>Kills the running tool, if any, and makes pending conversions fail.</summary>
    public void Stop() => _stopped = true;

    public bool Convert(ConversionJob job)
    {
        job.Status = "Converting";
        try
        {
            var ok = Dispatch(job);
            if (ok && job.Verify && job.TargetFormat.ToUpperInvariant() == "CHD")
            {
                var chdOut = OutPath(job, job.FilePath, ".chd");
                if (File.Exists(chdOut))
                {
                    Log($"[VERIFY] Verifying CHD integrity: {Path.GetFileName(chdOut)}");
                    if (!Validator.VerifyChd(chdOut, Log)) ok = false;
                }
            }

            job.Status = ok ? "Done" : "Failed";
            return ok;
        }
        catch (Exception e)
        {
            job.Error = e.Message;
            job.Status = "Failed";
            Log($"[ERROR] {e.Message}");
            return false;
        }
        finally
        {
            Cleanup(job);
        }
    }

    private bool Dispatch(ConversionJob job)
    {
        var info = job.GetFileInfo();
        var src = job.FilePath;

        if (!string.IsNullOrWhiteSpace(job.ForcePlatform))
        {
            Log($"[INFO] Platform override: using '{job.ForcePlatform}' " +
                $"(auto-detected: {(info.HasError ? "UNKNOWN" : info.Platform)})");
        }

        if (info.HasError)
        {
            Log($"[ERROR] {info.Error}");
            job.Error = info.Error;
            return false;
        }

        var fmt = info.Format;
        var tgt = job.TargetFormat.ToUpperInvariant();

        if (fmt == "ECM")
        {
            return FromEcm(job, src, tgt);
        }

        var valid = Detector.GetValidTargets(fmt);
        if (!valid.Contains(tgt) && tgt != "BIN/CUE" && tgt != "FILES")
        {
            var err = $"Cannot convert {fmt} → {tgt}. " +
                $"Supported targets for {fmt}: {(valid.Count > 0 ? string.Join(", ", valid) : "none")}";
            return Fail(job, err, "[ERROR] ");
        }

        if (tgt == "CHD") return ToChd(job, src, fmt, info);

        if (fmt == "CHD" && (tgt is "ISO" or "BIN" or "BIN/CUE" or "GDI")) return FromChd(job, src, tgt, info);

        if (tgt == "CSO") return ToCso(job, src);
        if (tgt == "RVZ") return ToRvz(job, src);

        if ((fmt is "RVZ" or "WIA" or "WBFS" or "GCZ") && tgt == "ISO") return FromNodtool(job, src);
        if ((fmt is "CSO" or "ZSO") && tgt == "ISO") return CsoToIso(job, src);

        if (tgt == "ECM") return ToEcm(job, src);

        if (fmt == "XISO" && (tgt is "ISO" or "FILES")) return XisoToFiles(job, src);
        if (tgt == "XISO") return ToXiso(job, src);

        if (((fmt is "WUD" or "WUX" or "NKIT" or "WUA") && (tgt is "ISO" or "WUA" or "WUD")) ||
            (fmt == "ISO" && tgt == "NKIT"))
        {
            return NkitConvert(job, src, tgt);
        }

        if ((fmt is "CCI" or "ZAR") && tgt == "ISO") return XboxConvert(job, src);

        return Fail(job, $"Unhandled conversion route: {fmt} → {tgt}", "[ERROR] ");
    }

    private bool ToChd(ConversionJob job, string src, string fmt, DetectionResult info)
    {
        var chdman = Detector.GetChdmanPath();
        var output = OutPath(job, src, ".chd");

        string subCmd;
        if (fmt is "GDI" or "CUE" or "BIN" or "CDI" or "TOC")
        {
            subCmd = "createcd";
        }
        else if (fmt is "ISO" or "IMG")
        {
            var platform = info.Platform;
            var mediaOverride = job.Media?.Trim().ToLowerInvariant();

            if (mediaOverride == "cd")
            {
                subCmd = "createcd";
            }
            else if (mediaOverride == "dvd")
            {
                subCmd = "createdvd";
            }
            else if (CdPlatforms.Any(kw => platform.Contains(kw, StringComparison.OrdinalIgnoreCase)))
            {
                subCmd = "createcd";
            }
            else if (DvdPlatforms.Any(kw => platform.Contains(kw, StringComparison.OrdinalIgnoreCase)))
            {
                subCmd = "createdvd";
            }
            else
            {
                return Fail(
                    job,
                    $"Unsupported or ambiguous media type for platform '{platform}'. Please specify --media cd or --media dvd.",
                    "[ERROR] ");
            }
        }
        else
        {
            subCmd = "createcd";
        }

        var isCd = subCmd == "createcd";
        var compressionMap = isCd ? ChdCdCompression : ChdDvdCompression;
        var defaultCodec = isCd ? "cdlz" : "zlib";
        var codecOption = job.AudioCodec?.Trim().ToLowerInvariant();

        string compressionCodec;
        if (isCd && codecOption is "compat" or "vorbis")
        {
            // zlib only: every CHD reader handles it, unlike FLAC or Zstandard. This replaces
            // the original's "vorbis" choice, whose codec ("cdav") chdman does not have;
            // the old value is still accepted so saved settings keep working.
            compressionCodec = "cdzl";
        }
        else if (isCd && codecOption == "lossy")
        {
            // LZMA packs data tighter than Zstandard, and every libchdr-based player reads
            // these three; FLAC wins on the pre-processed audio
            compressionCodec = "cdlz,cdzl,cdfl";
        }
        else if (isCd && codecOption == "flac")
        {
            compressionCodec = "cdlz,cdfl";
        }
        else
        {
            compressionCodec = compressionMap.TryGetValue(job.Compression, out var c) ? c : defaultCodec;
        }

        var input = src;
        if (fmt == "TOC")
        {
            // A pregap chdman wrote both in the BIN and as "ZERO" in the TOC would be counted twice
            var repaired = TocSheet.Repair(src);
            if (repaired != null) Logger.Log("TOC: pregap already stored in the BIN, track start corrected");

            // chdman picks its parser from the extension: a TOC named ".iso" would be read as a
            // raw image. Hand it a copy under the right name, next to the BIN it refers to.
            if (repaired != null || !Path.GetExtension(src).Equals(".toc", StringComparison.OrdinalIgnoreCase))
            {
                input = Path.Combine(PathUtil.DirName(src), $"{Path.GetFileNameWithoutExtension(src)}.openrom-tmp.toc");
                if (repaired != null) File.WriteAllText(input, repaired, System.Text.Encoding.Latin1);
                else File.Copy(src, input, overwrite: true);
                job.TempFiles.Add(input);
            }
        }
        if (fmt == "BIN")
        {
            var cueInput = info.PairedCue;
            if (string.IsNullOrEmpty(cueInput))
            {
                cueInput = AutoCue(src);
                if (cueInput != null) job.TempFiles.Add(cueInput);
            }
            if (cueInput != null) input = cueInput;
        }

        LossyAudio.Prepared? lossy = null;
        if (isCd && codecOption == "lossy" && Path.GetExtension(input).ToLowerInvariant() is ".cue" or ".toc")
        {
            lossy = PrepareLossyAudio(job, input);
            if (lossy != null) input = lossy.CuePath;
        }

        try
        {
            Log($"[CHD] {Path.GetFileName(src)} → {Path.GetFileName(output)}");
            return Run([chdman, subCmd, "-i", input, "-o", output, "--compression", compressionCodec], job);
        }
        finally
        {
            if (lossy != null) TryDeleteDirectory(lossy.WorkDirectory);
        }
    }

    /// <summary>
    /// Writes a temporary copy of the image with its audio tracks reduced in precision.
    /// Returns null (the conversion then stays lossless) when there is nothing to reduce.
    /// </summary>
    private LossyAudio.Prepared? PrepareLossyAudio(ConversionJob job, string cuePath)
    {
        var workDir = Path.Combine(job.OutputDir, $".openrom-lossy-{Guid.NewGuid():N}");
        try
        {
            Log("[LOSSY] Reducing the precision of the audio tracks...");
            var prepared = LossyAudio.Prepare(cuePath, workDir, Log, pct =>
            {
                job.Progress = pct;
                _onProgress?.Invoke(job, pct);
            });

            if (prepared == null)
            {
                Log("[LOSSY] No audio track to process: the image is converted unchanged.");
                TryDeleteDirectory(workDir);
                return null;
            }

            var inv = CultureInfo.InvariantCulture;
            Log($"[LOSSY] {(prepared.AudioSeconds / 60).ToString("F1", inv)} min of audio, " +
                $"{prepared.AverageBitsRemoved.ToString("F1", inv)} bits removed per sample on average.");
            return prepared;
        }
        catch (Exception e)
        {
            Log($"[WARN] Lossy audio preparation failed, converting losslessly: {e.Message}");
            TryDeleteDirectory(workDir);
            return null;
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
        catch
        {
            // Leftover temporary folder
        }
    }

    private bool FromChd(ConversionJob job, string src, string tgt, DetectionResult info)
    {
        var chdman = Detector.GetChdmanPath();
        var chdType = info.ChdType ?? "cd";

        if (tgt == "ISO" && chdType != "dvd")
        {
            // chdman would write a cdrdao TOC (a text file) under the .iso name
            Log("[WARN] CD-type CHD extracted as BIN/CUE (ISO is for DVD images)");
            tgt = "BIN/CUE";
        }

        List<string> cmd;
        if (chdType != "dvd" && (tgt == "GDI" || chdType == "gd"))
        {
            // A GD-ROM only comes back correctly as a GDI and its track files
            cmd = [chdman, "extractcd", "-i", src, "-o", OutPath(job, src, ".gdi")];
            tgt = "GDI";
        }
        else if (tgt is "BIN" or "BIN/CUE" or "GDI")
        {
            if (chdType == "dvd")
            {
                Log("[WARN] DVD-type CHD extracted as ISO (BIN/CUE is for CD images)");
                cmd = [chdman, "extractdvd", "-i", src, "-o", OutPath(job, src, ".iso")];
            }
            else
            {
                cmd =
                [
                    chdman, "extractcd", "-i", src, "-o", OutPath(job, src, ".cue"),
                    "--outputbin", OutPath(job, src, ".bin"),
                ];
            }
        }
        else
        {
            cmd = [chdman, chdType == "dvd" ? "extractdvd" : "extractcd", "-i", src, "-o", OutPath(job, src, ".iso")];
        }

        Log($"[CHD EXTRACT] {Path.GetFileName(src)} → {tgt}");
        return Run(cmd, job);
    }

    private bool ToCso(ConversionJob job, string src)
    {
        var maxcso = AppConfig.GetToolPath("maxcso");
        var output = OutPath(job, src, ".cso");
        List<string> cmd = [maxcso, $"--threads={Environment.ProcessorCount}", src, "-o", output];
        if (job.Compression == "Max")
        {
            cmd.Insert(1, "--use-zopfli");
        }
        else if (job.Compression == "High")
        {
            cmd.Insert(1, "--use-zlib");
        }
        Log($"[CSO] {Path.GetFileName(src)} → {Path.GetFileName(output)}");
        return Run(cmd, job);
    }

    private bool CsoToIso(ConversionJob job, string src)
    {
        var maxcso = AppConfig.GetToolPath("maxcso");
        var output = OutPath(job, src, ".iso");
        Log($"[CSO→ISO] {Path.GetFileName(src)} → {Path.GetFileName(output)}");
        return Run([maxcso, "--decompress", src, "-o", output], job);
    }

    private bool ToEcm(ConversionJob job, string src)
    {
        var ecm = AppConfig.GetToolPath("ecm");
        var output = OutPath(job, src, "ecm");
        Log($"[ECM] {Path.GetFileName(src)} → {Path.GetFileName(output)}");
        return Run([ecm, src, output], job);
    }

    private bool FromEcm(ConversionJob job, string src, string tgt)
    {
        var unecm = AppConfig.GetToolPath("unecm");
        // Lower case, so the result is "game.bin" rather than "game.BIN"
        var output = OutPath(job, src, tgt.ToLowerInvariant());
        Log($"[UNECM] {Path.GetFileName(src)} → {Path.GetFileName(output)}");

        var ok = Run([unecm, src, output], job);
        if (ok && File.Exists(output))
        {
            var extFound = Detector.GetExtension(output);
            var targetExt = tgt.ToLowerInvariant();
            if (targetExt is "iso" or "bin" && extFound != targetExt)
            {
                var newOut = Path.Combine(
                    job.OutputDir,
                    Detector.GetOutputName(Path.GetFileName(output), targetExt));
                try
                {
                    File.Move(output, newOut, overwrite: true);
                    Log($"[UNECM AUTO-DETECT] Renamed output to: {Path.GetFileName(newOut)}");
                }
                catch (Exception e)
                {
                    Log($"[WARN] Failed to rename {output} to {newOut}: {e.Message}");
                }
            }
        }
        return ok;
    }

    private bool ToXiso(ConversionJob job, string src)
    {
        var xiso = AppConfig.GetToolPath("extract-xiso");
        Log($"[XISO] {Path.GetFileName(src)} — repacking to XISO...");
        return Run([xiso, "-r", src], job);
    }

    private bool XisoToFiles(ConversionJob job, string src)
    {
        var xiso = AppConfig.GetToolPath("extract-xiso");
        var outDir = Path.Combine(job.OutputDir, $"{Path.GetFileNameWithoutExtension(src)}_extracted");
        Directory.CreateDirectory(outDir);
        Log($"[XISO→FILES] Extracting {Path.GetFileName(src)} → {outDir}/");
        Log("[XISO→FILES] Output is a folder of extracted files, not a single ISO.");
        return Run([xiso, "-x", src, "-d", outDir], job);
    }

    private bool ToRvz(ConversionJob job, string src)
    {
        var nodtool = AppConfig.GetToolPath("nodtool");
        var output = OutPath(job, src, "rvz");
        Log($"[RVZ] {Path.GetFileName(src)} → {Path.GetFileName(output)}");
        return Run([nodtool, "convert", src, output], job);
    }

    private bool FromNodtool(ConversionJob job, string src)
    {
        var nodtool = AppConfig.GetToolPath("nodtool");
        var output = OutPath(job, src, "iso");
        var fmt = Path.GetExtension(src).ToUpperInvariant().Replace(".", string.Empty);
        Log($"[{fmt}→ISO] {Path.GetFileName(src)} → {Path.GetFileName(output)}");
        return Run([nodtool, "convert", src, output], job);
    }

    private bool NkitConvert(ConversionJob job, string src, string tgt)
    {
        var nkit = AppConfig.GetToolPath("nkit");
        var ext = tgt == "NKIT" ? "nkit.iso" : tgt.ToLowerInvariant();
        var output = OutPath(job, src, ext);
        Log($"[NKIT] {Path.GetFileName(src)} → {Path.GetFileName(output)}");
        return Run([nkit, "convert", "-i", src, "-o", output], job);
    }

    private bool XboxConvert(ConversionJob job, string src)
    {
        var xgdtool = AppConfig.GetToolPath("xgdtool");
        Log($"[Xbox→ISO] {Path.GetFileName(src)} → ISO via XGDTool");
        return Run([xgdtool, "--xiso", src, "--out", job.OutputDir], job);
    }

    private bool Run(IReadOnlyList<string> cmd, ConversionJob job)
    {
        var toolPath = cmd[0];
        if (Path.IsPathFullyQualified(toolPath) && !File.Exists(toolPath))
        {
            return Fail(
                job,
                $"Tool not found: \"{Path.GetFileName(toolPath)}\" is missing from the assets folder. " +
                "Please reinstall OpenROM or set the tool path manually in Settings.");
        }

        Log($"  cmd: {string.Join(' ', cmd.Select((part, i) => i == 0 ? Path.GetFileName(part) : part))}");
        var lastLine = string.Empty;

        try
        {
            // Unlike the Dart original (which buffers everything until the tool exits),
            // lines are forwarded while the tool runs so the UI gets live progress.
            var result = ProcessRunner.Run(
                toolPath,
                cmd.Skip(1),
                onLine: line =>
                {
                    if (_stopped) return;
                    var trimmed = line.TrimEnd();
                    if (trimmed.Length == 0) return;

                    lastLine = trimmed;
                    Log($"  {trimmed}");
                    var pct = ParseProgress(trimmed);
                    if (pct != null)
                    {
                        job.Progress = pct.Value;
                        _onProgress?.Invoke(job, pct.Value);
                    }
                },
                shouldStop: () => _stopped,
                encoding: Encoding.UTF8);

            if (_stopped)
            {
                job.Error = "Process terminated by user";
                return false;
            }

            if (result.ExitCode == 0)
            {
                Log("  ✅ Command executed successfully");
                job.Progress = 100.0;
                _onProgress?.Invoke(job, 100.0);
                return true;
            }

            return Fail(
                job,
                lastLine.Length > 0
                    ? $"Process failed (code {result.ExitCode}): {lastLine}"
                    : $"Process failed with exit code {result.ExitCode}");
        }
        catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 2)
        {
            // ERROR_FILE_NOT_FOUND: not bundled, so the bare name was tried on the PATH
            return Fail(
                job,
                $"Tool not found: \"{Path.GetFileName(toolPath)}\" is neither in the assets folder nor on the PATH. " +
                @"Add it to assets\windows or set its path in config.json.");
        }
        catch (Exception e)
        {
            return Fail(job, $"Tool failed: {e.Message}");
        }
    }

    private bool Fail(ConversionJob job, string error, string logPrefix = "  ❌ ")
    {
        job.Error = error;
        Log($"{logPrefix}{error}");
        return false;
    }

    private static string OutPath(ConversionJob job, string src, string ext) =>
        Path.Combine(job.OutputDir, Detector.GetOutputName(Path.GetFileName(src), ext));

    private void Log(string msg)
    {
        Logger.Log(msg);
        try
        {
            _onLog?.Invoke(msg);
        }
        catch
        {
            // A faulty listener must not abort the conversion
        }
    }

    private static void Cleanup(ConversionJob job)
    {
        foreach (var f in job.TempFiles)
        {
            try
            {
                if (File.Exists(f))
                {
                    File.Delete(f);
                    Logger.Log($"[CLEANUP] Removed temp file: {Path.GetFileName(f)}");
                }
            }
            catch (Exception e)
            {
                Logger.Log($"[CLEANUP WARN] Could not remove {f}: {e.Message}");
            }
        }
    }

    private string? AutoCue(string binPath)
    {
        var cuePath = Path.Combine(
            PathUtil.DirName(binPath),
            $"{Path.GetFileNameWithoutExtension(binPath)}_auto.cue");
        var trackMode = CueGenerator.DetectBinMode(binPath);

        Log($"[AUTO-CUE] Detected BIN mode: {trackMode}");
        try
        {
            File.WriteAllText(cuePath, CueGenerator.BuildSingleTrackCue(Path.GetFileName(binPath), trackMode));
            Log($"[AUTO-CUE] Generated CUE file: {Path.GetFileName(cuePath)}");
            return cuePath;
        }
        catch (Exception e)
        {
            Log($"[WARN] Could not write auto CUE: {e.Message}");
            return null;
        }
    }

    [GeneratedRegex(@"\b(?:cpu|memory|ram|disk|swap|usage|load)\b", RegexOptions.IgnoreCase)]
    private static partial Regex NoiseRegex();

    [GeneratedRegex(@"(?:progress|complete|done)?\s*(\d+(?:\.\d+)?)\s*%", RegexOptions.IgnoreCase)]
    private static partial Regex PercentRegex();

    [GeneratedRegex(@"Wrote\s+(\d+)\s+of\s+(\d+)\s+bytes", RegexOptions.IgnoreCase)]
    private static partial Regex BytesRegex();

    internal static double? ParseProgress(string line)
    {
        if (NoiseRegex().IsMatch(line)) return null;

        var m = PercentRegex().Match(line);
        if (m.Success)
        {
            return double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var pct)
                ? pct
                : null;
        }

        var mBytes = BytesRegex().Match(line);
        if (mBytes.Success &&
            long.TryParse(mBytes.Groups[1].Value, out var written) &&
            long.TryParse(mBytes.Groups[2].Value, out var total) &&
            total > 0)
        {
            return written / (double)total * 100.0;
        }

        return null;
    }
}
