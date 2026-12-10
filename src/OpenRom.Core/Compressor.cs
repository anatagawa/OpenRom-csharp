// OpenROM — Universal ROM Compression Suite
// C# port of the Dart core by M5 Dev | GPL v3

using System.IO.Compression;
using OpenRom.Core.Internal;

namespace OpenRom.Core;

public sealed class CompressionJob
{
    private readonly string _format = "zip";
    private readonly string _level = "normal";

    public required string FilePath { get; init; }
    public required string OutputDir { get; init; }

    /// <summary>"zip" | "extract" | "7z"</summary>
    public string Format
    {
        get => _format;
        init => _format = value.ToLowerInvariant();
    }

    /// <summary>"fast" | "normal" | "ultra"</summary>
    public string Level
    {
        get => _level;
        init => _level = value.ToLowerInvariant();
    }

    public bool DeleteSource { get; init; }

    /// <summary>Queued | Compressing | Extracting | Done | Failed</summary>
    public string Status { get; set; } = "Queued";
    public double Progress { get; set; }
    public string? Error { get; set; }
}

public sealed class Compressor
{
    public static readonly IReadOnlySet<string> ExcludedExtensions = new HashSet<string>
    {
        ".chd", ".cso", ".rvz", ".7z", ".zip", ".gz", ".zst", ".csz", ".zso",
    };

    private readonly Action<string>? _onLog;
    private readonly Action<CompressionJob, double>? _onProgress;
    private volatile bool _stopped;

    public Compressor(Action<string>? onLog = null, Action<CompressionJob, double>? onProgress = null)
    {
        _onLog = onLog;
        _onProgress = onProgress;
    }

    public void Stop() => _stopped = true;

    private void Log(string msg)
    {
        try
        {
            _onLog?.Invoke(msg);
        }
        catch
        {
            // A faulty listener must not abort the job
        }
    }

    private void UpdateProgress(CompressionJob job, double pct)
    {
        job.Progress = Math.Clamp(pct, 0.0, 100.0);
        try
        {
            _onProgress?.Invoke(job, job.Progress);
        }
        catch
        {
            // A faulty listener must not abort the job
        }
    }

    public static bool IsAlreadyCompressed(string filepath) =>
        ExcludedExtensions.Contains(Path.GetExtension(filepath).ToLowerInvariant());

    public bool Compress(CompressionJob job)
    {
        _stopped = false;
        if (job.Format == "extract")
        {
            return Extract(job);
        }

        if (!File.Exists(job.FilePath) && !Directory.Exists(job.FilePath))
        {
            job.Status = "Failed";
            job.Error = $"File or directory not found: {job.FilePath}";
            Log($"[ERROR] {job.Error}");
            return false;
        }

        if (IsAlreadyCompressed(job.FilePath))
        {
            job.Status = "Done";
            job.Error = "Skipped (already compressed)";
            Log($"[SKIP] {PathUtil.BaseName(job.FilePath)} is already compressed. Skipped.");
            UpdateProgress(job, 100.0);
            return true;
        }

        job.Status = "Compressing";
        UpdateProgress(job, 0.0);

        try
        {
            Directory.CreateDirectory(job.OutputDir);
            CompressZip(job);
            return Finish(job);
        }
        catch (Exception e)
        {
            job.Status = "Failed";
            job.Error = e.Message;
            Log($"[ERROR] Compression failed: {e.Message}");
            return false;
        }
    }

    public bool Extract(CompressionJob job)
    {
        _stopped = false;
        if (!File.Exists(job.FilePath))
        {
            job.Status = "Failed";
            job.Error = $"Archive file not found: {job.FilePath}";
            Log($"[ERROR] {job.Error}");
            return false;
        }

        job.Status = "Extracting";
        UpdateProgress(job, 0.0);

        try
        {
            Directory.CreateDirectory(job.OutputDir);
            if (!ExtractZip(job))
            {
                job.Status = "Failed";
                return false;
            }
            return Finish(job);
        }
        catch (Exception e)
        {
            job.Status = "Failed";
            job.Error = e.Message;
            Log($"[ERROR] Extraction failed: {e.Message}");
            return false;
        }
    }

    private bool Finish(CompressionJob job)
    {
        job.Status = "Done";
        UpdateProgress(job, 100.0);
        if (job.DeleteSource)
        {
            DeleteSourcePath(job.FilePath);
        }
        return true;
    }

    // Like the original, every non-"extract" format (including "7z") produces a ZIP.
    private void CompressZip(CompressionJob job)
    {
        var outPath = Path.Combine(job.OutputDir, $"{PathUtil.BaseNameWithoutExtension(job.FilePath)}.zip");
        Log($"[ZIP] Compressing {PathUtil.BaseName(job.FilePath)} → {Path.GetFileName(outPath)}");

        var level = job.Level switch
        {
            "fast" => CompressionLevel.Fastest,
            "ultra" => CompressionLevel.SmallestSize,
            _ => CompressionLevel.Optimal,
        };

        if (File.Exists(outPath)) File.Delete(outPath);

        if (File.Exists(job.FilePath))
        {
            using var zip = ZipFile.Open(outPath, ZipArchiveMode.Create);
            zip.CreateEntryFromFile(job.FilePath, Path.GetFileName(job.FilePath), level);
        }
        else
        {
            ZipFile.CreateFromDirectory(job.FilePath, outPath, level, includeBaseDirectory: true);
        }
        UpdateProgress(job, 50.0);
    }

    private bool ExtractZip(CompressionJob job)
    {
        Log($"[UNZIP] Extracting {Path.GetFileName(job.FilePath)} → {job.OutputDir}");

        using var archive = ZipFile.OpenRead(job.FilePath);
        var total = archive.Entries.Count == 0 ? 1 : archive.Entries.Count;
        var basePath = PathUtil.Canonical(job.OutputDir);

        for (var i = 0; i < archive.Entries.Count; i++)
        {
            if (_stopped) return false;
            var entry = archive.Entries[i];
            var destPath = Path.GetFullPath(Path.Combine(basePath, entry.FullName)).TrimEnd('\\', '/');

            // Zip-Slip security check
            if (!PathUtil.IsWithin(basePath, destPath))
            {
                throw new InvalidDataException($"Malicious archive entry (Zip Slip): {entry.FullName}");
            }

            if (ZipUtil.IsFile(entry))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
                entry.ExtractToFile(destPath, overwrite: true);
            }
            else
            {
                Directory.CreateDirectory(destPath);
            }

            UpdateProgress(job, (i + 1) / (double)total * 100.0);
        }

        return true;
    }

    private void DeleteSourcePath(string filepath)
    {
        try
        {
            if (File.Exists(filepath))
            {
                File.Delete(filepath);
                Log($"[CLEANUP] Deleted source file: {filepath}");
            }
            else if (Directory.Exists(filepath))
            {
                Directory.Delete(filepath, recursive: true);
                Log($"[CLEANUP] Deleted source directory: {filepath}");
            }
        }
        catch (Exception e)
        {
            Log($"[WARN] Failed to delete source {filepath}: {e.Message}");
        }
    }
}
