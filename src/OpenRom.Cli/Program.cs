// OpenROM CLI — Universal ROM Compression Suite
// C# port of the Dart CLI by M5 Dev | GPL v3

using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using OpenRom.Core;

namespace OpenRom.Cli;

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static bool _isJson;

    private static void RenderProgress(string label, double pct, int width = 28)
    {
        var filled = Math.Clamp((int)(width * pct / 100), 0, width);
        var bar = new string('█', filled) + new string('░', width - filled);
        var pctText = pct.ToString("F1", CultureInfo.InvariantCulture).PadLeft(5);
        Console.Write($"\r  \x1B[36m{bar}\x1B[0m \x1B[33m{pctText}%\x1B[0m  \x1B[90m{label}\x1B[0m");
    }

    private static void ClearProgress() => Console.Write($"\r{new string(' ', 80)}\r");

    private static void JsonPrint(Dictionary<string, object?> obj) =>
        Console.WriteLine(JsonSerializer.Serialize(obj, JsonOptions));

    private static void JsonLog(string msg)
    {
        if (_isJson) JsonPrint(new() { ["type"] = "log", ["message"] = msg });
    }

    private static void ReportProgress(string file, double pct)
    {
        if (_isJson)
        {
            JsonPrint(new() { ["type"] = "progress", ["file"] = file, ["percent"] = pct });
        }
        else
        {
            RenderProgress(file, pct);
        }
    }

    /// <summary>Prints the outcome either as a "done" JSON event or as plain text.</summary>
    private static void Done(bool success, string text, Dictionary<string, object?>? extra = null)
    {
        if (_isJson)
        {
            var json = new Dictionary<string, object?> { ["type"] = "done", ["success"] = success };
            foreach (var (key, value) in extra ?? []) json[key] = value;
            JsonPrint(json);
        }
        else
        {
            Console.WriteLine(text);
        }
    }

    private static void Failed(string text, Exception e) =>
        Done(false, $"{text}{e.Message}", new() { ["error"] = e.Message });

    private static void Error(string message)
    {
        if (_isJson)
        {
            JsonPrint(new() { ["type"] = "error", ["message"] = message });
        }
        else
        {
            Console.WriteLine(message);
        }
    }

    private static string OutputDirFor(string? output, string file) =>
        output ?? Path.GetDirectoryName(Path.GetFullPath(file)) ?? Directory.GetCurrentDirectory();

    private static CliArgs BuildParser() => new CliArgs()
        .AddOption("input", "single input ROM file", abbr: 'i')
        .AddOption("folder", "convert all supported ROMs in a folder", abbr: 'f')
        .AddOption("detect", "detect file format and info")
        .AddOption("convert", "single file to convert (alias for --input)")
        .AddMultiOption("compress", "file(s) to compress into ZIP/7Z")
        .AddMultiOption("extract", "file(s) to extract from ZIP/7Z")
        .AddMultiOption("m3u", "disc file(s) to generate an M3U playlist for")
        .AddOption("generate-cue", "generate CUE file for a BIN file")
        .AddOption("merge-bins", "merge multi-track BIN files referenced by CUE")
        .AddOption("detect-header", "detect copier header on ROM file")
        .AddOption("tool-path", "get resolved path for a tool")
        .AddOption("remove-header", "remove copier header from ROM file")
        .AddOption("import-dat", "import a No-Intro or Redump DAT file into OpenROM")
        .AddOption("scan-roms", "scan a ROM folder against imported DATs and show matches")
        .AddOption("rename-roms", "rename ROMs in a folder to canonical DAT names")
        // Dreamcast DCP patch
        .AddOption("dcp", "apply a Dreamcast DCP patch (.dcp) to an extracted disc directory")
        .AddOption("disc-dir", "extracted Dreamcast disc directory (used with --dcp)")
        // IP.BIN editor
        .AddOption("read-ipbin", "read and display IP.BIN fields from a standalone IP.BIN or GDI")
        .AddOption("read-gdi", "read and display GDI tracks")
        .AddOption("write-ipbin", "IP.BIN file to modify")
        .AddOption("set-title", "set game title in IP.BIN")
        .AddOption("set-region", "set region code (e.g. JUE)")
        .AddFlag("set-vga", "enable VGA in IP.BIN")
        .AddFlag("region-free", "enable all regions in IP.BIN")
        // Options
        .AddOption("format", "output format: CHD, CSO, ECM, ISO, BIN, BIN/CUE, XISO, ZIP, 7Z", abbr: 'F')
        .AddOption("force-platform", "override automatic platform detection")
        .AddOption("media", "media type override for CHD creation: cd or dvd")
        .AddOption("audio-codec", "CD codecs for CHD: flac (lossless) | compat (zlib only) | lossy (smallest, audio tracks lose precision)", defaultsTo: "flac")
        .AddOption("lossy-rate", "bit-rate cap of --audio-codec lossy: 0 (smallest) to 8 (near lossless)", defaultsTo: "1")
        .AddOption("1g1r", "filter 1G1R duplicates in a folder")
        .AddOption("priority", "region priority order for 1G1R filter (comma-separated)", defaultsTo: "USA,Europe,Japan")
        .AddFlag("list-dats", "list all imported DAT files")
        .AddFlag("dry-run", "simulate rename without actually renaming files")
        .AddFlag("json", "output results/progress in JSON format")
        .AddOption("output", "output directory or file path", abbr: 'o')
        .AddOption("compression", "compression level: Normal | High | Max", abbr: 'c', defaultsTo: "Normal")
        .AddOption("level", "compression level for ZIP tools: fast | normal | ultra", defaultsTo: "normal")
        .AddFlag("delete-source", "delete source file(s) after successful operation")
        .AddFlag("no-backup", "do not keep a .bak backup file when removing header")
        .AddFlag("absolute", "use absolute file paths in M3U playlist")
        .AddFlag("verify", "verify CHD integrity after conversion")
        .AddFlag("verify-only", "verify an existing CHD file without converting")
        .AddFlag("list-formats", "print supported conversion formats and exit")
        .AddFlag("quiet", "suppress per-job log output", abbr: 'q')
        .AddFlag("help", "show this help", abbr: 'h')
        .AddFlag("version", "show version", abbr: 'v');

    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        var parser = BuildParser();

        if (args.Length == 0)
        {
            Console.WriteLine("OpenROM CLI — Universal ROM Toolkit\nUsage: openrom-core [options]");
            return 0;
        }

        try
        {
            parser.Parse(args);
        }
        catch (FormatException e)
        {
            Console.Error.WriteLine($"Error parsing arguments: {e.Message}");
            return 2;
        }

        if (parser.Flag("help"))
        {
            Console.WriteLine("OpenROM CLI — Universal ROM Toolkit\nUsage: openrom-core [options]\n");
            Console.WriteLine(parser.Usage());
            return 0;
        }

        if (parser.Flag("version"))
        {
            var ver = VersionReader.ReadAppVersion();
            if (ver == "unknown")
            {
                ver = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? ver;
            }
            Console.WriteLine($"OpenROM v{ver}");
            return 0;
        }

        _isJson = parser.Flag("json");

        // Core log lines are echoed as "[timestamp] message"; keep stdout machine-readable
        // in JSON mode (they are forwarded as {"type":"log"} events instead).
        Logger.EchoToConsole = !_isJson && !parser.Flag("quiet");

        if (int.TryParse(parser["lossy-rate"], out var lossyRate))
        {
            LossyAudio.RateParameter = Math.Clamp(lossyRate, 0, 8);
        }

        try
        {
            return Run(parser);
        }
        catch (Exception e)
        {
            Failed("❌ ", e);
            return 2;
        }
    }

    private static int Run(CliArgs opts)
    {
        var output = opts["output"];

        if (opts["tool-path"] is { } toolName)
        {
            var toolPath = AppConfig.GetToolPath(toolName);
            if (_isJson)
            {
                JsonPrint(new() { ["path"] = toolPath });
            }
            else
            {
                Console.WriteLine(toolPath);
            }
            return 0;
        }

        if (opts["detect"] is { } detectPath)
        {
            var info = Detector.DetectFile(detectPath);
            info.FilePath = detectPath;
            info.FileName = Path.GetFileName(detectPath);
            if (_isJson)
            {
                JsonPrint(info.ToJson());
            }
            else if (info.HasError)
            {
                Console.WriteLine($"Error: {info.Error}");
            }
            else
            {
                Console.WriteLine($"File: {info.FileName}");
                Console.WriteLine($"  Format: {info.Format}");
                Console.WriteLine($"  Platform: {info.Platform}");
                Console.WriteLine($"  Size: {info.SizeStr}");
                Console.WriteLine($"  Valid targets: {string.Join(", ", info.ValidTargets)}");
            }
            return info.HasError ? 2 : 0;
        }

        if (opts.Flag("list-formats"))
        {
            Console.WriteLine("\nSupported conversions:\n");
            foreach (var (src, targets) in Detector.ConversionList)
            {
                Console.WriteLine($"  {src,-8}  →  {string.Join(", ", targets)}");
            }
            return 0;
        }

        if (opts.Flag("verify-only"))
        {
            var file = opts["input"] ?? opts["convert"];
            if (file == null)
            {
                Error(_isJson ? "--verify-only requires --input FILE" : "Error: --verify-only requires --input FILE");
                return 2;
            }
            var ok = Validator.VerifyChd(file, msg =>
            {
                if (_isJson)
                {
                    JsonLog(msg);
                }
                else
                {
                    Console.WriteLine($"  {msg}");
                }
            });
            Done(ok, ok ? "✅ CHD is valid." : "❌ CHD verification failed.");
            return ok ? 0 : 1;
        }

        if (opts.Multi("compress").Count > 0)
        {
            return RunArchiveJobs(opts.Multi("compress"), opts["format"] ?? "zip", opts, extract: false);
        }

        if (opts.Multi("extract").Count > 0)
        {
            return RunArchiveJobs(opts.Multi("extract"), "extract", opts, extract: true);
        }

        if (opts.Multi("m3u").Count > 0)
        {
            var discFiles = opts.Multi("m3u");
            try
            {
                var m3uFile = M3uGenerator.GenerateM3u(
                    discFiles,
                    OutputDirFor(output, discFiles[0]),
                    relative: !opts.Flag("absolute"));
                Done(true, $"✅ Created M3U playlist: {m3uFile}", new() { ["output"] = m3uFile });
                return 0;
            }
            catch (Exception e)
            {
                Failed("❌ Failed to generate M3U — ", e);
                return 2;
            }
        }

        if (opts["generate-cue"] is { } binFile)
        {
            try
            {
                var mode = CueGenerator.DetectBinMode(binFile);
                var cueFile = CueGenerator.GenerateCue(binFile, output);
                Done(
                    true,
                    $"Detected mode: {mode}\n✅ Created CUE: {cueFile}",
                    new() { ["output"] = cueFile, ["detected_mode"] = mode });
                return 0;
            }
            catch (Exception e)
            {
                Failed("❌ Failed to generate CUE — ", e);
                return 2;
            }
        }

        if (opts["merge-bins"] is { } cue)
        {
            try
            {
                var tracks = BinMerger.ParseCue(cue);
                var res = BinMerger.MergeBins(cue, output, pct => ReportProgress(Path.GetFileName(cue), pct));
                if (!_isJson) ClearProgress();
                Done(true, $"✅ Merged: {res.MergedBinPath}", new()
                {
                    ["merged_bin"] = res.MergedBinPath,
                    ["merged_cue"] = res.MergedCuePath,
                    ["tracks_count"] = tracks.Count,
                });
                return 0;
            }
            catch (Exception e)
            {
                if (!_isJson) ClearProgress();
                Failed("❌ Failed to merge BINs — ", e);
                return 2;
            }
        }

        if (opts["detect-header"] is { } headerFile)
        {
            var res = HeaderRemover.DetectHeader(headerFile);
            if (res == null)
            {
                Done(
                    false,
                    "No copier header detected or file format unsupported.",
                    new() { ["error"] = "No header detected or unsupported format" });
                return 1;
            }
            Done(
                true,
                $"System: {res.System}\n" +
                $"Header Found: {(res.HasHeader ? "true" : "false")} ({res.HeaderSize} bytes)\n" +
                $"Confidence: {res.Confidence}",
                new()
                {
                    ["system"] = res.System,
                    ["header_size"] = res.HeaderSize,
                    ["has_header"] = res.HasHeader,
                    ["confidence"] = res.Confidence,
                });
            return 0;
        }

        if (opts["remove-header"] is { } romFile)
        {
            try
            {
                var cleanRom = HeaderRemover.RemoveHeader(romFile, output, backup: !opts.Flag("no-backup"));
                Done(true, $"✅ Clean ROM: {cleanRom}", new() { ["output"] = cleanRom });
                return 0;
            }
            catch (Exception e)
            {
                Failed("❌ Failed to remove header — ", e);
                return 2;
            }
        }

        if (opts["1g1r"] is { } folder1G1R)
        {
            var priority = (opts["priority"] ?? "USA,Europe,Japan").Split(',').Select(s => s.Trim()).ToList();
            var dry = opts.Flag("dry-run");

            try
            {
                var summary = OneGOneR.Filter(folder1G1R, priority, dryRun: dry);
                if (_isJson)
                {
                    Done(true, string.Empty, summary.ToJson());
                }
                else
                {
                    Console.WriteLine($"1G1R Filter {(dry ? "[DRY RUN] " : "")}Results for {folder1G1R}:");
                    Console.WriteLine($"  Total Files: {summary.TotalFiles}");
                    Console.WriteLine($"  Kept: {summary.KeptCount}");
                    Console.WriteLine($"  Moved Duplicates: {summary.MovedCount}");
                    foreach (var r in summary.Results)
                    {
                        Console.WriteLine(r.IsWinner
                            ? $"  ✅ Kept: {r.FileName}"
                            : $"  📁 Duplicate -> {r.FileName} ({r.Reason})");
                    }
                }
                return 0;
            }
            catch (Exception e)
            {
                Failed("❌ 1G1R filter failed: ", e);
                return 2;
            }
        }

        if (opts["import-dat"] is { } dat)
        {
            try
            {
                var info = RomRenamer.ImportDat(dat);
                Done(true, $"✅ Imported: {info.Name}", info.ToJson());
                return 0;
            }
            catch (Exception e)
            {
                Failed("❌ ", e);
                return 2;
            }
        }

        if (opts.Flag("list-dats"))
        {
            var dats = RomRenamer.ListDats();
            if (_isJson)
            {
                Done(true, string.Empty, new() { ["dats"] = dats.Select(d => d.ToJson()).ToList() });
            }
            else if (dats.Count == 0)
            {
                Console.WriteLine("No DATs imported yet.");
            }
            else
            {
                Console.WriteLine("Imported DATs:");
                foreach (var d in dats)
                {
                    Console.WriteLine($"  {d.Name} (Source: {d.Source}, Games: {d.GameCount})");
                }
            }
            return 0;
        }

        if (opts["scan-roms"] is { } scanFolder)
        {
            var datPaths = ImportedDatPaths();
            if (datPaths == null) return 2;

            RomRenamer.ScanFolder(scanFolder, datPaths, ReportProgress, PrintScanResult);
            return 0;
        }

        if (opts["rename-roms"] is { } renameFolder)
        {
            var dry = opts.Flag("dry-run");
            var datPaths = ImportedDatPaths();
            if (datPaths == null) return 2;

            var scanResults = RomRenamer.ScanFolder(renameFolder, datPaths);
            foreach (var r in RomRenamer.RenameRoms(scanResults, dryRun: dry))
            {
                var oldName = Path.GetFileName(r.OriginalPath);
                var newName = Path.GetFileName(r.NewPath);
                if (_isJson)
                {
                    JsonPrint(new()
                    {
                        ["type"] = "rename",
                        ["from"] = oldName,
                        ["to"] = newName,
                        ["success"] = r.Success,
                        ["dry_run"] = dry,
                        ["error"] = r.Error,
                    });
                }
                else
                {
                    var failure = r.Success ? string.Empty : $"  ✗ {r.Error}";
                    Console.WriteLine($"  {(dry ? "[DRY] " : "")}{oldName} -> {newName}{failure}");
                }
            }
            return 0;
        }

        if (opts["dcp"] is { } dcp)
        {
            var discDir = opts["disc-dir"];
            if (discDir == null)
            {
                if (_isJson)
                {
                    Error("--disc-dir is required with --dcp");
                }
                else
                {
                    Console.Error.WriteLine("--disc-dir is required with --dcp");
                }
                return 1;
            }
            var res = new DcpPatcher(onLog: JsonLog).Apply(dcp, discDir, output ?? Path.Combine(discDir, "patched"));
            Done(res.Success, res.Success ? "✅ DCP applied." : $"❌ DCP failed: {res.Error}", new()
            {
                ["files_patched"] = res.FilesPatched,
                ["ipbin_replaced"] = res.IpBinReplaced,
                ["error"] = res.Error,
            });
            return res.Success ? 0 : 1;
        }

        if (opts["read-ipbin"] is { } ipbinPath)
        {
            var fields = ReadIpBin(ipbinPath);
            if (_isJson)
            {
                Done(true, string.Empty, new() { ["fields"] = fields.ToJson() });
            }
            else
            {
                foreach (var (key, value) in fields.Fields) Console.WriteLine($"  {key}: {value}");
                Console.WriteLine($"  regions: [{string.Join(", ", fields.Regions ?? [])}]");
            }
            return 0;
        }

        if (opts["read-gdi"] is { } gdiPath)
        {
            var tracks = GdiReader.ParseGdi(gdiPath).Select(t => t.ToJson()).ToList();
            Console.WriteLine(JsonSerializer.Serialize(tracks, JsonOptions));
            return 0;
        }

        if (opts["write-ipbin"] is { } ipbinFile)
        {
            var fields = IpBinEditor.Read(ipbinFile);
            if (opts["set-title"] is { } title)
            {
                fields["product_name"] = title.Length > 16 ? title[..16] : title;
                fields["product_name_2"] = title.Length > 16 ? title[16..Math.Min(title.Length, 32)] : string.Empty;
            }
            if (opts["set-region"] is { } region)
            {
                var reg = region.ToUpperInvariant();
                fields.Regions = IpBinEditor.RegionFlags.Where(f => reg.Contains(f.Key)).Select(f => f.Value).ToList();
            }
            if (opts.Flag("region-free")) IpBinEditor.SetRegionFree(fields);
            if (opts.Flag("set-vga")) IpBinEditor.SetVgaEnabled(fields);

            var outPath = output ?? ipbinFile;
            IpBinEditor.Write(fields, outPath);
            Done(true, $"✅ IP.BIN written to: {outPath}", new() { ["output"] = outPath });
            return 0;
        }

        return RunConversions(opts);
    }

    /// <summary>The help text promises "standalone IP.BIN or GDI": honour the GDI case too.</summary>
    private static IpBinData ReadIpBin(string path) =>
        path.EndsWith(".gdi", StringComparison.OrdinalIgnoreCase)
            ? IpBinEditor.Parse(GdiReader.ExtractIpBinFromGdi(path), path)
            : IpBinEditor.Read(path);

    private static List<string>? ImportedDatPaths()
    {
        var dats = RomRenamer.ListDats();
        if (dats.Count == 0)
        {
            Error("No DATs imported.");
            return null;
        }
        return dats.Select(d => d.StoredPath!).ToList();
    }

    private static void PrintScanResult(RomScanResult r)
    {
        if (!_isJson) ClearProgress();

        if (r.Error.Length > 0)
        {
            if (_isJson)
            {
                JsonPrint(new() { ["type"] = "result", ["file"] = r.FileName, ["matched"] = false, ["error"] = r.Error });
            }
            else
            {
                Console.WriteLine($"  ✗ {r.FileName} ({r.Error})");
            }
        }
        else if (r.Matched)
        {
            if (_isJson)
            {
                JsonPrint(new()
                {
                    ["type"] = "result",
                    ["file"] = r.FileName,
                    ["matched"] = true,
                    ["canonical_name"] = r.CanonicalName,
                    ["crc32"] = r.Crc32,
                    ["suggested_filename"] = r.SuggestedFileName,
                });
            }
            else
            {
                Console.WriteLine($"  ✅ {r.FileName} -> {r.SuggestedFileName}");
            }
        }
        else if (_isJson)
        {
            JsonPrint(new() { ["type"] = "result", ["file"] = r.FileName, ["matched"] = false, ["crc32"] = r.Crc32 });
        }
        else
        {
            Console.WriteLine($"  ? {r.FileName} [{r.Crc32}]");
        }
    }

    private static int RunArchiveJobs(IReadOnlyList<string> files, string format, CliArgs opts, bool extract)
    {
        var failed = 0;

        foreach (var file in files)
        {
            var job = new CompressionJob
            {
                FilePath = file,
                OutputDir = OutputDirFor(opts["output"], file),
                Format = format,
                Level = opts["level"] ?? "normal",
                DeleteSource = opts.Flag("delete-source"),
            };
            var compressor = new Compressor(JsonLog, (j, pct) => ReportProgress(Path.GetFileName(j.FilePath), pct));

            var ok = extract ? compressor.Extract(job) : compressor.Compress(job);
            if (!_isJson) ClearProgress();
            if (!ok) failed++;
            ReportJobOutcome(ok, file, job.Error);
        }
        return failed == 0 ? 0 : 1;
    }

    private static void ReportJobOutcome(bool ok, string file, string? error)
    {
        if (_isJson)
        {
            var json = new Dictionary<string, object?> { ["type"] = "done", ["success"] = ok };
            if (!ok) json["error"] = error;
            JsonPrint(json);
        }
        else if (!ok)
        {
            Console.WriteLine($"❌ {Path.GetFileName(file)}: {error}");
        }
    }

    private static int RunConversions(CliArgs opts)
    {
        var inputFile = opts["input"] ?? opts["convert"];
        var folder = opts["folder"];

        if (inputFile == null && folder == null)
        {
            Error(_isJson ? "Provide --input FILE or --folder DIR" : "Error: Provide --input FILE or --folder DIR");
            return 2;
        }

        List<string> sources = inputFile != null
            ? [inputFile]
            : Detector.DetectFolder(folder!).Select(item => item.FilePath!).ToList();

        var jobs = sources
            .Select(source => new ConversionJob
            {
                FilePath = source,
                OutputDir = opts["output"] ?? (inputFile != null ? OutputDirFor(null, source) : folder!),
                TargetFormat = opts["format"] ?? "CHD",
                Compression = opts["compression"] ?? "Normal",
                Verify = opts.Flag("verify"),
                ForcePlatform = opts["force-platform"],
                Media = opts["media"],
                AudioCodec = opts["audio-codec"] ?? "flac",
            })
            .ToList();

        if (jobs.Count == 0)
        {
            return 2;
        }

        var converter = new Converter(JsonLog, (job, pct) => ReportProgress(Path.GetFileName(job.FilePath), pct));
        var failed = 0;

        foreach (var job in jobs)
        {
            var ok = converter.Convert(job);
            if (!_isJson) ClearProgress();
            if (!ok) failed++;
            ReportJobOutcome(ok, job.FilePath, job.Error);
        }

        return failed == 0 ? 0 : 1;
    }
}
