// OpenROM — Universal ROM Compression Suite
// C# port of the Dart core by M5 Dev | GPL v3

using System.IO.Compression;
using OpenRom.Core.Internal;

namespace OpenRom.Core;

public sealed class DcpResult
{
    public bool Success { get; set; }
    public int FilesPatched { get; set; }
    public int XdeltaApplied { get; set; }
    public bool IpBinReplaced { get; set; }
    public string? Error { get; set; }

    internal static DcpResult Failure(string error) => new() { Error = error };
}

/// <summary>Applies a Dreamcast .dcp patch to an extracted disc directory.</summary>
public sealed class DcpPatcher
{
    private static readonly string[] XdeltaExtensions = [".xdelta3", ".xdelta", ".xd", ".vcdiff"];

    private readonly Action<string>? _onLog;
    private readonly Action<double>? _onProgress;

    public DcpPatcher(Action<string>? onLog = null, Action<double>? onProgress = null)
    {
        _onLog = onLog;
        _onProgress = onProgress;
    }

    private void Log(string msg)
    {
        Logger.Log(msg);
        try
        {
            _onLog?.Invoke(msg);
        }
        catch
        {
            // A faulty listener must not abort the patch
        }
    }

    private void UpdateProgress(double pct)
    {
        try
        {
            _onProgress?.Invoke(pct);
        }
        catch
        {
            // A faulty listener must not abort the patch
        }
    }

    private static string ResolveInside(string basePath, string entryName)
    {
        var destPath = Path.GetFullPath(Path.Combine(basePath, entryName)).TrimEnd('\\', '/');
        if (!PathUtil.IsWithin(basePath, destPath))
        {
            throw new InvalidDataException($"Malicious archive entry detected (Path Traversal): {entryName}");
        }
        return destPath;
    }

    public DcpResult Apply(string dcpPath, string discDir, string outputDir, bool ignoreChecksum = false)
    {
        if (!File.Exists(dcpPath))
        {
            return DcpResult.Failure($"DCP file not found: {dcpPath}");
        }
        if (!Directory.Exists(discDir))
        {
            return DcpResult.Failure($"Disc directory not found: {discDir}");
        }

        var sourcePath = PathUtil.Canonical(discDir);
        var outputPath = PathUtil.Canonical(outputDir);
        if (PathUtil.IsWithin(sourcePath, outputPath))
        {
            return DcpResult.Failure("Output directory must be outside the source disc directory.");
        }

        // Patch a sibling staging directory first so the requested output remains
        // untouched if archive decoding or patching fails halfway through.
        var stagingDir = $"{outputPath}.openrom-staging-{DateTime.UtcNow.Ticks}";
        try
        {
            Directory.CreateDirectory(stagingDir);
        }
        catch (Exception e)
        {
            return DcpResult.Failure($"Could not create staging directory: {e.Message}");
        }

        try
        {
            Log("[DCP] Copying source disc to output directory...");
            CopyTree(sourcePath, stagingDir);
            UpdateProgress(10.0);
        }
        catch (Exception e)
        {
            TryDeleteDirectory(stagingDir);
            return DcpResult.Failure($"Could not stage source disc: {e.Message}");
        }

        var result = new DcpResult();

        try
        {
            using var archive = ZipFile.OpenRead(dcpPath);
            var entries = archive.Entries;

            var total = entries.Count == 0 ? 1 : entries.Count;
            Log($"[DCP] Archive contains {total} entries.");

            var basePath = PathUtil.Canonical(stagingDir);
            var xdeltaEntries = new List<ZipArchiveEntry>();

            for (var i = 0; i < entries.Count; i++)
            {
                UpdateProgress(10.0 + i / (double)total * 80.0);

                var entry = entries[i];
                var name = entry.FullName;
                var destPath = ResolveInside(basePath, name);

                if (name.Equals("bootsector/ip.bin", StringComparison.OrdinalIgnoreCase))
                {
                    entry.ExtractToFile(Path.Combine(stagingDir, "IP.BIN"), overwrite: true);
                    result.IpBinReplaced = true;
                    Log("[DCP] Replaced IP.BIN from patch.");
                    continue;
                }

                if (name.StartsWith("xdelta/", StringComparison.Ordinal) ||
                    name.StartsWith("xdelta\\", StringComparison.Ordinal))
                {
                    if (ZipUtil.IsFile(entry)) xdeltaEntries.Add(entry);
                    continue;
                }

                if (!ZipUtil.IsFile(entry)) continue;

                Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
                entry.ExtractToFile(destPath, overwrite: true);
                result.FilesPatched++;
                Log($"[DCP] Replaced: {name}");
            }

            if (xdeltaEntries.Count > 0)
            {
                result.XdeltaApplied = ApplyXdeltaPatches(xdeltaEntries, basePath, ignoreChecksum);
                result.FilesPatched += result.XdeltaApplied;
            }

            UpdateProgress(100.0);
            Directory.CreateDirectory(outputPath);
            CopyTree(stagingDir, outputPath);
            result.Success = true;
            Log($"[DCP] Done. Files patched: {result.FilesPatched}, " +
                $"xdelta: {result.XdeltaApplied}, " +
                $"IP.BIN replaced: {result.IpBinReplaced}");
            return result;
        }
        catch (Exception e)
        {
            result.Error = e.Message;
            Log($"[DCP ERROR] {e.Message}");
            return result;
        }
        finally
        {
            TryDeleteDirectory(stagingDir);
        }
    }

    private int ApplyXdeltaPatches(List<ZipArchiveEntry> xdeltaEntries, string basePath, bool ignoreChecksum)
    {
        var xdelta3 = AppConfig.GetToolPath("xdelta3");
        var applied = 0;

        var tempDir = Directory.CreateTempSubdirectory("openrom_dcp_").FullName;
        try
        {
            foreach (var entry in xdeltaEntries)
            {
                var relativePatchName = entry.FullName["xdelta/".Length..];
                var targetName = relativePatchName.Replace('\\', '/');

                var ext = XdeltaExtensions.FirstOrDefault(
                    e => targetName.EndsWith(e, StringComparison.OrdinalIgnoreCase));
                if (ext != null) targetName = targetName[..^ext.Length];

                var sourcePath = ResolveInside(basePath, targetName);
                var patchedPath = $"{sourcePath}.patched";
                var patchTmp = Path.Combine(tempDir, PathUtil.BaseName(relativePatchName));

                if (!File.Exists(sourcePath))
                {
                    Log($"[DCP WARN] xdelta source not found: {targetName} — skipping");
                    continue;
                }

                entry.ExtractToFile(patchTmp, overwrite: true);

                List<string> args = ["-d"];
                if (ignoreChecksum) args.Add("-n");
                args.AddRange(["-s", sourcePath, patchTmp, patchedPath]);

                try
                {
                    var res = ProcessRunner.Run(xdelta3, args);
                    if (res.ExitCode == 0)
                    {
                        File.Move(patchedPath, sourcePath, overwrite: true);
                        applied++;
                        Log($"[DCP xdelta] Patched: {targetName}");
                    }
                    else
                    {
                        Log($"[DCP xdelta ERROR] {targetName}: {res.StdErr.Trim()}");
                    }
                }
                catch
                {
                    Log("[DCP ERROR] xdelta3 binary execution failed.");
                    break;
                }
            }
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }

        return applied;
    }

    private static void CopyTree(string srcDir, string dstDir)
    {
        foreach (var file in Directory.EnumerateFiles(srcDir, "*", SearchOption.AllDirectories))
        {
            var dstPath = Path.Combine(dstDir, Path.GetRelativePath(srcDir, file));
            Directory.CreateDirectory(Path.GetDirectoryName(dstPath)!);
            File.Copy(file, dstPath, overwrite: true);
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
            // Leftover temp directory
        }
    }
}
