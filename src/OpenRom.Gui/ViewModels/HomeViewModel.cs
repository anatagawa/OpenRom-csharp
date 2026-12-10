// OpenROM — Universal ROM Compression Suite
// C# port of the Flutter GUI by M5 Dev | GPL v3

using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using OpenRom.Core;
using OpenRom.Gui.Models;
using OpenRom.Gui.Services;

namespace OpenRom.Gui.ViewModels;

/// <summary>The conversion queue and its execution log.</summary>
public sealed class HomeViewModel : ObservableObject
{
    private const int MaxLogLines = 5000;

    private bool _isConverting;
    private bool _showTerminal;

    public HomeViewModel()
    {
        Jobs.CollectionChanged += (_, _) => RaiseQueueState();
        ThemeService.Instance.Changed += RefreshJobs;
        Loc.Instance.PropertyChanged += (_, _) =>
        {
            RefreshJobs();
            Raise(nameof(ConvertText));
        };
    }

    public ObservableCollection<JobItem> Jobs { get; } = [];

    /// <summary>Raised with each new log line (null = log cleared).</summary>
    public event Action<string?>? LogAdded;

    /// <summary>Asks whether an unrecognised disc is a "cd" or a "dvd" (null = cancelled).</summary>
    public Func<JobItem, string?>? PromptMedia { get; set; }

    /// <summary>Replaces a picked file by the one to queue instead (a BIN by its CUE sheet, say).</summary>
    public Func<string, string>? ResolveInput { get; set; }

    /// <summary>When set, only the files it accepts enter the queue.</summary>
    public Predicate<DetectionResult>? AcceptFile { get; set; }

    /// <summary>When set, decides each job's output format instead of the Settings default.</summary>
    public Func<JobItem, string>? SelectTarget { get; set; }

    public bool IsConverting
    {
        get => _isConverting;
        private set
        {
            if (Set(ref _isConverting, value)) RaiseQueueState();
        }
    }

    public bool ShowTerminal
    {
        get => _showTerminal;
        set => Set(ref _showTerminal, value);
    }

    public bool HasJobs => Jobs.Count > 0;
    public bool CanConvert => Jobs.Count > 0 && !IsConverting;
    public bool HasCompleted => Jobs.Any(j => j.Status is JobStatus.Done or JobStatus.Failed);

    public string ConvertText
    {
        get
        {
            var text = IsConverting ? Loc.Instance["statusConverting"]
                : Jobs.Count > 0 ? Loc.Instance.Format("convertButtonWithCount", ("count", Jobs.Count))
                : Loc.Instance["convertButton"];
            return text.ToUpper();
        }
    }

    private void RaiseQueueState()
    {
        Raise(nameof(HasJobs));
        Raise(nameof(CanConvert));
        Raise(nameof(HasCompleted));
        Raise(nameof(ConvertText));
    }

    private void RefreshJobs()
    {
        foreach (var job in Jobs) job.RefreshAppearance();
    }

    private void Log(string line)
    {
        LogAdded?.Invoke(line);
    }

    public void ClearLogs() => LogAdded?.Invoke(null);

    /// <summary>Adds files, and the supported files directly inside dropped folders.</summary>
    public void AddFilesFromPaths(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            if (File.Exists(path))
            {
                AddFile(path, requireKnownFormat: false);
            }
            else if (Directory.Exists(path))
            {
                foreach (var file in Directory.EnumerateFiles(path))
                {
                    AddFile(file, requireKnownFormat: true);
                }
            }
        }
    }

    private void AddFile(string path, bool requireKnownFormat)
    {
        path = ResolveInput?.Invoke(path) ?? path;
        if (Jobs.Any(j => string.Equals(j.Rom.FilePath, path, StringComparison.OrdinalIgnoreCase))) return;

        var rom = Detector.DetectFile(path);
        if (rom.HasError || (requireKnownFormat && rom.Format == "UNKNOWN")) return;

        if (AcceptFile != null && !AcceptFile(rom)) return;

        rom.FilePath = path;
        rom.FileName = Path.GetFileName(path);

        var job = new JobItem(rom);
        if (SelectTarget != null) job.TargetFormat = SelectTarget(job);
        Jobs.Add(job);
        _ = job.CheckRetroAchievementsAsync();
        if (rom.Format == "CHD") _ = IdentifyChdAsync(job);
    }

    private static readonly SemaphoreSlim ChdProbes = new(2);

    /// <summary>
    /// Finds out which system a CHD holds. That needs chdman, so it runs in the background and
    /// the card is updated when the answer comes.
    /// </summary>
    private static async Task IdentifyChdAsync(JobItem job)
    {
        await ChdProbes.WaitAsync();
        try
        {
            var platform = await Task.Run(() => ChdInspector.GuessPlatform(job.Rom.FilePath!));
            if (platform != null) job.SetPlatform(platform);
        }
        finally
        {
            ChdProbes.Release();
        }
    }

    public void RemoveJob(JobItem job)
    {
        if (IsConverting) return;
        Jobs.Remove(job);
    }

    public void ClearCompleted()
    {
        foreach (var job in Jobs.Where(j => j.Status is JobStatus.Done or JobStatus.Failed).ToList())
        {
            Jobs.Remove(job);
        }
    }

    public void MoveJob(JobItem job, JobItem target)
    {
        if (IsConverting) return;
        var from = Jobs.IndexOf(job);
        var to = Jobs.IndexOf(target);
        if (from >= 0 && to >= 0 && from != to) Jobs.Move(from, to);
    }

    /// <summary>Converts the whole queue with the defaults chosen in Settings.</summary>
    public async Task StartConversionAsync()
    {
        if (Jobs.Count == 0 || IsConverting) return;

        var globalFormat = Prefs.GetString("default_format") ?? "CHD";
        var compression = Prefs.GetString("default_compression") ?? "Normal";
        var audioCodec = Prefs.GetString("cd_audio_codec") ?? "flac";
        var verify = Prefs.GetBool("verify_conversion");
        var outputDir = Prefs.GetBool("same_folder", true) ? string.Empty : Prefs.GetString("output_dir") ?? string.Empty;

        IsConverting = true;
        ShowTerminal = true;
        Log($"[START] Batch conversion started at {DateTime.Now:yyyy-MM-dd HH:mm:ss}");

        foreach (var job in Jobs.ToList())
        {
            if (SelectTarget != null)
            {
                job.TargetFormat = SelectTarget(job);
            }
            else if (globalFormat.Length > 0 && (job.Rom.ValidTargets.Contains(globalFormat) || globalFormat == "BIN/CUE"))
            {
                job.TargetFormat = globalFormat;
            }
            job.Compression = compression;
            job.Verify = verify;
            job.AudioCodec = audioCodec;
            job.EstimatedOutputSize = JobItem.EstimateSize(job.Rom.SizeBytes, job.TargetFormat, job.Compression);

            // Only ISO / IMG need the answer: every other source format is a CD image by nature
            // (the original also asks for CUE, GDI and BIN files, where the reply is unused).
            if (job.TargetFormat.ToUpperInvariant() == "CHD" &&
                job.Rom.Format is "ISO" or "IMG" &&
                job.Platform is "UNKNOWN" or "Unknown Disc" or "ROM File" &&
                string.IsNullOrEmpty(job.Media) &&
                PromptMedia != null)
            {
                job.Media = PromptMedia(job);
                if (string.IsNullOrEmpty(job.Media))
                {
                    Fail(job, OpenRomError.ConversionFailed,
                        "Error: Platform could not be detected. Please specify media type.");
                    continue;
                }
            }

            job.Status = JobStatus.Converting;
            RaiseQueueState();

            try
            {
                await Task.Run(() => RunConversion(job, outputDir));
                job.Status = JobStatus.Done;
            }
            catch (OpenRomException e)
            {
                Fail(job, e.Error, e.Details ?? e.Error.Message());
            }
            catch (Exception e)
            {
                Fail(job, OpenRomError.UnknownError, e.Message);
            }
            RaiseQueueState();
        }

        IsConverting = false;
        Log("[FINISHED] All jobs processed.");
    }

    private void Fail(JobItem job, OpenRomError error, string message)
    {
        job.Status = JobStatus.Failed;
        job.Error = error;
        job.ErrorMessage = message;
        Log($"[ERROR] {message}");
        RaiseQueueState();
    }

    // Runs on a worker thread
    private void RunConversion(JobItem job, string outputDir)
    {
        var path = job.Rom.FilePath!;
        if (!File.Exists(path))
        {
            throw new OpenRomException(OpenRomError.FileNotFound, $"File not found: {path}");
        }
        if (outputDir.Length > 0 && !Directory.Exists(outputDir))
        {
            throw new OpenRomException(OpenRomError.OutputDirNotFound, $"Output directory not found: {outputDir}");
        }

        var dispatcher = Application.Current.Dispatcher;
        var coreJob = new ConversionJob
        {
            FilePath = path,
            OutputDir = outputDir.Length > 0 ? outputDir : Path.GetDirectoryName(Path.GetFullPath(path))!,
            TargetFormat = job.TargetFormat,
            Compression = job.Compression,
            Verify = job.Verify,
            Media = job.Media,
            AudioCodec = job.AudioCodec,
        };

        // Send priority keeps these ahead of the continuation that reports the job's outcome,
        // whatever priority that continuation inherits: the log stays in chronological order.
        var converter = new Converter(
            onLog: msg => dispatcher.BeginInvoke(DispatcherPriority.Send, () =>
            {
                job.Logs.Add(msg);
                if (job.Logs.Count > MaxLogLines) job.Logs.RemoveAt(0);
                Log(msg);
            }),
            onProgress: (_, pct) => dispatcher.BeginInvoke(DispatcherPriority.Send, () => job.Progress = pct));

        if (converter.Convert(coreJob)) return;

        var error = coreJob.Error ?? "Conversion failed";
        var kind =
            error.StartsWith("Tool not found", StringComparison.Ordinal) ||
            error.StartsWith("Tool failed", StringComparison.Ordinal) ? OpenRomError.ToolFailed :
            error.StartsWith("Cannot convert", StringComparison.Ordinal) ||
            error.StartsWith("Unhandled conversion", StringComparison.Ordinal) ? OpenRomError.UnsupportedFormat :
            error.Contains("denied", StringComparison.OrdinalIgnoreCase) ? OpenRomError.PermissionDenied :
            OpenRomError.ConversionFailed;
        throw new OpenRomException(kind, error);
    }
}
