// OpenROM — Universal ROM Compression Suite
// C# port of the Dart core by M5 Dev | GPL v3

using System.IO.Compression;
using System.Security.Cryptography;
using OpenRom.Core.Internal;

namespace OpenRom.Core;

/// <summary>
/// Universal Dreamcast Patcher (DCP) builder.
/// Compares two extracted disc directory trees (original and modified)
/// and creates a .dcp (ZIP) archive compatible with UDP v2.1.7.
/// </summary>
public sealed class DcpBuilder
{
    private readonly string _originalDir;
    private readonly string _modifiedDir;
    private readonly string _outputFile;
    private readonly bool _useXdelta;
    private readonly Action<string>? _onLog;
    private readonly Action<double>? _onProgress;

    public DcpBuilder(
        string originalDir,
        string modifiedDir,
        string outputFile,
        bool useXdelta = true,
        Action<string>? onLog = null,
        Action<double>? onProgress = null)
    {
        _originalDir = originalDir;
        _modifiedDir = modifiedDir;
        _outputFile = outputFile;
        _useXdelta = useXdelta;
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
            // A faulty listener must not abort the build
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
            // A faulty listener must not abort the build
        }
    }

    public void Build()
    {
        if (!Directory.Exists(_originalDir))
        {
            throw new DirectoryNotFoundException($"Original disc directory not found: {_originalDir}");
        }
        if (!Directory.Exists(_modifiedDir))
        {
            throw new DirectoryNotFoundException($"Modified disc directory not found: {_modifiedDir}");
        }

        Log("[DCP Builder] Scanning directory differences...");
        UpdateProgress(5.0);

        var tempDir = Directory.CreateTempSubdirectory("openrom_dcp_build_").FullName;
        try
        {
            // Archive path -> file providing its content
            var pendingEntries = new List<(string ArchivePath, string File)>();
            var modFiles = Directory.GetFiles(_modifiedDir, "*", SearchOption.AllDirectories);
            var totalFiles = modFiles.Length == 0 ? 1 : modFiles.Length;

            var diffed = 0;
            var added = 0;
            var ipbinAdded = false;

            var xdelta3Path = AppConfig.GetToolPath("xdelta3");
            var canUseXdelta = _useXdelta && File.Exists(xdelta3Path);

            if (_useXdelta && !canUseXdelta)
            {
                Log($"[DCP Builder WARN] xdelta3 tool not found at \"{xdelta3Path}\". Falling back to verbatim files.");
            }

            for (var i = 0; i < modFiles.Length; i++)
            {
                UpdateProgress(5.0 + (i + 1) / (double)totalFiles * 80.0);

                var modFile = modFiles[i];
                var relPath = Path.GetRelativePath(_modifiedDir, modFile).Replace('\\', '/');
                var normRelLower = relPath.ToLowerInvariant();

                // Bootsector / IP.BIN handling
                if (normRelLower is "bootsector/ip.bin" or "ip.bin")
                {
                    var candidates = new[]
                    {
                        Path.Combine(_originalDir, "bootsector", "IP.BIN"),
                        Path.Combine(_originalDir, "IP.BIN"),
                    };
                    var origIpBin = candidates.FirstOrDefault(File.Exists);

                    if (origIpBin == null || !FilesEqual(origIpBin, modFile))
                    {
                        Log("[DCP Builder] Adding bootsector/IP.BIN");
                        pendingEntries.Add(("bootsector/IP.BIN", modFile));
                        ipbinAdded = true;
                    }
                    continue;
                }

                if (normRelLower.StartsWith("bootsector/", StringComparison.Ordinal))
                {
                    continue;
                }

                var origFile = Path.Combine(_originalDir, relPath.Replace('/', Path.DirectorySeparatorChar));

                if (!File.Exists(origFile))
                {
                    Log($"[DCP Builder] Adding verbatim: {relPath}");
                    pendingEntries.Add((relPath, modFile));
                    added++;
                    continue;
                }

                if (FilesEqual(origFile, modFile))
                {
                    continue;
                }

                if (!canUseXdelta)
                {
                    Log($"[DCP Builder] Adding changed file verbatim: {relPath}");
                    pendingEntries.Add((relPath, modFile));
                    added++;
                    continue;
                }

                var patchTmpPath = Path.Combine(tempDir, $"patch_{diffed}.xd");
                Log($"[DCP Builder] Encoding xdelta diff for {relPath}...");

                if (EncodeXdelta(xdelta3Path, origFile, modFile, patchTmpPath) && File.Exists(patchTmpPath))
                {
                    pendingEntries.Add(($"xdelta/{relPath}.xdelta", patchTmpPath));
                    diffed++;
                }
                else
                {
                    Log($"[DCP Builder WARN] xdelta encoding failed for {relPath}. Including verbatim.");
                    pendingEntries.Add((relPath, modFile));
                    added++;
                }
            }

            // Sort pending entries deterministically by archive path
            pendingEntries.Sort((a, b) => string.CompareOrdinal(a.ArchivePath, b.ArchivePath));

            Log($"[DCP Builder] Writing DCP archive to {_outputFile}...");
            UpdateProgress(90.0);

            Directory.CreateDirectory(PathUtil.DirName(_outputFile));
            if (File.Exists(_outputFile)) File.Delete(_outputFile);
            using (var archive = ZipFile.Open(_outputFile, ZipArchiveMode.Create))
            {
                foreach (var (archivePath, file) in pendingEntries)
                {
                    archive.CreateEntryFromFile(file, archivePath, CompressionLevel.Optimal);
                }
            }

            UpdateProgress(100.0);
            Log($"[DCP Builder] Complete. Added verbatim: {added}, xdelta diffs: {diffed}, IP.BIN included: {ipbinAdded}");
        }
        finally
        {
            try
            {
                Directory.Delete(tempDir, recursive: true);
            }
            catch
            {
                // Leftover temp directory
            }
        }
    }

    private bool EncodeXdelta(string xdelta3Path, string origFile, string modFile, string outputTmpFile)
    {
        try
        {
            return ProcessRunner.Run(xdelta3Path, ["-e", "-s", origFile, modFile, outputTmpFile]).ExitCode == 0;
        }
        catch (Exception e)
        {
            Log($"[DCP Builder ERROR] xdelta execution failed: {e.Message}");
            return false;
        }
    }

    private static bool FilesEqual(string a, string b)
    {
        if (new FileInfo(a).Length != new FileInfo(b).Length) return false;

        using var streamA = File.OpenRead(a);
        using var streamB = File.OpenRead(b);
        return SHA256.HashData(streamA).AsSpan().SequenceEqual(SHA256.HashData(streamB));
    }
}
