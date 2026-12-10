// OpenROM — Universal ROM Compression Suite
// C# port of the Flutter GUI by M5 Dev | GPL v3

using System.Collections.ObjectModel;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OpenRom.Core;
using OpenRom.Gui.Dialogs;
using OpenRom.Gui.Models;
using OpenRom.Gui.Services;

namespace OpenRom.Gui.Views;

/// <summary>Compressor, M3U, CUE generator, BIN merger, header remover, CUE editor, ROM renamer, 1G1R.</summary>
public partial class ToolsView : UserControl
{
    private static readonly string[] DiscExtensions = ["chd", "bin", "cue", "iso", "gdi", "img", "cdi"];
    private static readonly string[] HeaderExtensions = ["nes", "smc", "sfc", "fig", "swc", "gb", "gbc", "gba"];

    public ToolsView()
    {
        InitializeComponent();

        CompressorQueue.ItemsSource = _queue;
        _queue.CollectionChanged += (_, _) => RefreshCompressor();
        M3uDiscs.ItemsSource = _discRows;
        CleanerRegions.ItemsSource = _regionRows;

        Loc.Instance.PropertyChanged += (_, _) => RefreshTexts();
        RefreshTexts();
        RefreshRegions();
        LoadDats();
    }

    private void RefreshTexts()
    {
        M3uHint.Text = $"{Loc.Instance["m3uDropHint"]} (CHD, BIN, CUE, ISO, GDI, IMG, CDI)";
        RefreshCompressor();
    }

    private void OnTabChecked(object sender, RoutedEventArgs e)
    {
        if (Panels == null) return; // raised while the XAML is still loading
        var index = int.Parse((string)((RadioButton)sender).Tag);
        for (var i = 0; i < Panels.Children.Count; i++)
        {
            Panels.Children[i].Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private static string Selected(Panel chips) =>
        (string)chips.Children.OfType<RadioButton>().First(c => c.IsChecked == true).Tag;

    private static bool HasExtension(string path, IEnumerable<string> extensions) =>
        extensions.Contains(Path.GetExtension(path).TrimStart('.').ToLowerInvariant());

    /// <summary>Runs a tool action and reports failures with the standard error dialog.</summary>
    private static async Task<bool> Guard(Func<Task> action)
    {
        try
        {
            await action();
            return true;
        }
        catch (OpenRomException e)
        {
            AppDialog.ShowError(e.Error, e.Details);
        }
        catch (FileNotFoundException e)
        {
            AppDialog.ShowError(OpenRomError.FileNotFound, e.Message);
        }
        catch (UnauthorizedAccessException e)
        {
            AppDialog.ShowError(OpenRomError.PermissionDenied, e.Message);
        }
        catch (Exception e)
        {
            AppDialog.ShowError(OpenRomError.ConversionFailed, e.Message);
        }
        return false;
    }

    // ================= 0 · ROM Compressor =================

    private readonly ObservableCollection<QueueItem> _queue = [];
    private bool _compressing;

    private bool IsExtract => Selected(CompressorFormat) == "Extract";

    private void RefreshCompressor()
    {
        var count = _queue.Count;
        CompressorQueueTitle.Text = $"Queue ({count})";
        CompressorEmpty.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
        CompressorStart.IsEnabled = count > 0 && !_compressing;
        CompressorStart.Content = IsExtract
            ? $"Extract ({count} Files)"
            : Loc.Instance.Format("compressorButton", ("count", count));
        CompressorLevel.IsEnabled = !IsExtract;
        CompressorLevel.Opacity = IsExtract ? 0.4 : 1;
    }

    private void AddToCompressor(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            if (_queue.Any(i => i.FilePath == path)) continue;
            var item = new QueueItem(path);
            if (!IsExtract && Compressor.IsAlreadyCompressed(path)) item.MarkSkipped();
            _queue.Add(item);
        }
    }

    private void OnCompressorAddFiles(object sender, RoutedEventArgs e) => AddToCompressor(Pick.Files());

    private void OnCompressorAddFolder(object sender, RoutedEventArgs e)
    {
        if (Pick.Folder() is { } folder)
        {
            AddToCompressor(Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories));
        }
    }

    private void OnCompressorDrop(object sender, DragEventArgs e)
    {
        foreach (var path in Pick.Dropped(e))
        {
            AddToCompressor(Directory.Exists(path)
                ? Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
                : [path]);
        }
    }

    private void OnCompressorFormatClick(object sender, RoutedEventArgs e) => RefreshCompressor();

    private void OnCompressorSameFolderClick(object sender, RoutedEventArgs e) =>
        CompressorOutputRow.Visibility = CompressorSameFolder.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;

    private void OnCompressorPickOutput(object sender, RoutedEventArgs e)
    {
        if (Pick.Folder() is { } folder) CompressorOutput.Text = folder;
    }

    private void OnCompressorRemove(object sender, RoutedEventArgs e)
    {
        if (!_compressing && ((FrameworkElement)sender).DataContext is QueueItem item) _queue.Remove(item);
    }

    private void OnCompressorClear(object sender, RoutedEventArgs e)
    {
        if (!_compressing) _queue.Clear();
    }

    private async void OnCompressorStart(object sender, RoutedEventArgs e)
    {
        if (_queue.Count == 0 || _compressing) return;

        var extract = IsExtract;
        var format = Selected(CompressorFormat).ToLowerInvariant();
        var level = Selected(CompressorLevel).ToLowerInvariant();
        var deleteSource = CompressorDeleteSource.IsChecked == true;
        var customOutput = CompressorSameFolder.IsChecked == true ? string.Empty : CompressorOutput.Text;

        _compressing = true;
        RefreshCompressor();

        await Guard(async () =>
        {
            foreach (var item in _queue.ToList())
            {
                if (!extract && Compressor.IsAlreadyCompressed(item.FilePath))
                {
                    item.MarkSkipped();
                    continue;
                }

                item.Status = extract ? "Extracting" : "Compressing";
                item.Progress = 0;

                var job = new CompressionJob
                {
                    FilePath = item.FilePath,
                    OutputDir = customOutput.Length > 0 ? customOutput : Path.GetDirectoryName(Path.GetFullPath(item.FilePath))!,
                    Format = extract ? "extract" : format,
                    Level = level,
                    DeleteSource = deleteSource,
                };
                var compressor = new Compressor(onProgress: (_, pct) => Dispatcher.BeginInvoke(() => item.Progress = pct));

                var ok = await Task.Run(() => compressor.Compress(job));
                item.Error = ok ? null : job.Error;
                item.Status = ok ? "Done" : "Failed";
                if (ok) item.Progress = 100;
            }
        });

        _compressing = false;
        RefreshCompressor();
    }

    // ================= 1 · M3U Generator =================

    private readonly List<string> _discFiles = [];
    private readonly ObservableCollection<NumberedRow> _discRows = [];

    [GeneratedRegex(@"(?:disc|disk|cd)[\s\-_]*(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex DiscNumberRegex();

    [GeneratedRegex(@"[\s\-_]*[\(\[\{]?(?:Disc|Disk|CD)[\s\-_]*\d+[\)\]\}]?", RegexOptions.IgnoreCase)]
    private static partial Regex DiscTagRegex();

    private void AddDiscs(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            if (HasExtension(path, DiscExtensions) && !_discFiles.Contains(path)) _discFiles.Add(path);
        }

        static int DiscNumber(string path)
        {
            var match = DiscNumberRegex().Match(Path.GetFileName(path));
            return match.Success && int.TryParse(match.Groups[1].Value, out var n) ? n : 999;
        }

        var sorted = _discFiles.OrderBy(DiscNumber).ToList(); // stable
        _discFiles.Clear();
        _discFiles.AddRange(sorted);
        RefreshDiscs();
    }

    private void RefreshDiscs()
    {
        _discRows.Clear();
        for (var i = 0; i < _discFiles.Count; i++)
        {
            _discRows.Add(new NumberedRow(i + 1, Path.GetFileName(_discFiles[i]), _discFiles[i]));
        }

        if (_discFiles.Count > 0)
        {
            var first = Path.GetFileNameWithoutExtension(_discFiles[0]);
            var cleaned = DiscTagRegex().Replace(first, string.Empty).Trim();
            M3uFileName.Text = $"{(cleaned.Length > 0 ? cleaned : first)}.m3u";
            if (M3uOutput.Text.Length == 0) M3uOutput.Text = Path.GetDirectoryName(_discFiles[0]) ?? string.Empty;
        }
        M3uGenerate.IsEnabled = _discFiles.Count > 0;
        M3uSuccess.Text = string.Empty;
    }

    private void OnM3uAddFiles(object sender, RoutedEventArgs e) => AddDiscs(Pick.Files(DiscExtensions));

    private void OnM3uDrop(object sender, DragEventArgs e) => AddDiscs(Pick.Dropped(e));

    private void OnM3uRemove(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is NumberedRow row)
        {
            _discFiles.Remove(row.Path);
            RefreshDiscs();
        }
    }

    private void OnM3uPickOutput(object sender, RoutedEventArgs e)
    {
        if (Pick.Folder() is { } folder) M3uOutput.Text = folder;
    }

    private async void OnM3uGenerate(object sender, RoutedEventArgs e)
    {
        if (_discFiles.Count == 0) return;
        M3uSuccess.Text = string.Empty;

        var name = M3uFileName.Text.Trim();
        if (!name.EndsWith(".m3u", StringComparison.OrdinalIgnoreCase)) name += ".m3u";
        var outputPath = Path.Combine(M3uOutput.Text, name);
        var discs = _discFiles.ToList();

        await Guard(async () =>
        {
            var created = await Task.Run(() => M3uGenerator.GenerateM3u(discs, outputPath));
            M3uSuccess.Text = Loc.Instance.Format("m3uSuccess", ("filename", Path.GetFileName(created)));
        });
    }

    // ================= 2 · CUE Generator =================

    private string _binPath = string.Empty;

    private void SelectBin(string path)
    {
        _binPath = path;
        CueGenBin.Text = path;
        CueGenSuccess.Text = string.Empty;
        if (CueGenOutput.Text.Length == 0) CueGenOutput.Text = Path.GetDirectoryName(path) ?? string.Empty;
        CueGenMode.Text = $"{Loc.Instance["cueGeneratorDetectedMode"]}: {CueGenerator.DetectBinMode(path)}";
        CueGenStart.IsEnabled = true;
    }

    private void OnCueGenPickBin(object sender, RoutedEventArgs e)
    {
        if (Pick.File("bin") is { } path) SelectBin(path);
    }

    private void OnCueGenDrop(object sender, DragEventArgs e)
    {
        if (Pick.Dropped(e).FirstOrDefault(p => HasExtension(p, ["bin"])) is { } path) SelectBin(path);
    }

    private void OnCueGenPickOutput(object sender, RoutedEventArgs e)
    {
        if (Pick.Folder() is { } folder) CueGenOutput.Text = folder;
    }

    private async void OnCueGenStart(object sender, RoutedEventArgs e)
    {
        if (_binPath.Length == 0) return;
        CueGenSuccess.Text = string.Empty;
        var bin = _binPath;
        var output = CueGenOutput.Text;

        await Guard(async () =>
        {
            var cue = await Task.Run(() => CueGenerator.GenerateCue(bin, output.Length > 0 ? output : null));
            CueGenSuccess.Text = Loc.Instance.Format("cueGeneratorSuccess", ("filename", Path.GetFileName(cue)));
        });
    }

    // ================= 3 · BIN Merger =================

    private string _mergeCuePath = string.Empty;

    private void SelectMergeCue(string path)
    {
        _mergeCuePath = path;
        MergerCue.Text = path;
        MergerSuccess.Text = string.Empty;
        MergerProgress.Visibility = Visibility.Collapsed;
        if (MergerOutput.Text.Length == 0) MergerOutput.Text = Path.GetDirectoryName(path) ?? string.Empty;

        List<string> bins = [];
        try
        {
            bins = BinMerger.ParseCue(path).Select(t => t.File).OfType<string>().Distinct().ToList();
        }
        catch
        {
            // Unreadable CUE: nothing detected
        }
        MergerBins.ItemsSource = bins.Select(Path.GetFileName).ToList();
        MergerDetected.Text = Loc.Instance.Format("binMergerDetected", ("count", bins.Count));
        MergerStart.IsEnabled = true;
    }

    private void OnMergerPickCue(object sender, RoutedEventArgs e)
    {
        if (Pick.File("cue") is { } path) SelectMergeCue(path);
    }

    private void OnMergerDrop(object sender, DragEventArgs e)
    {
        if (Pick.Dropped(e).FirstOrDefault(p => HasExtension(p, ["cue"])) is { } path) SelectMergeCue(path);
    }

    private void OnMergerPickOutput(object sender, RoutedEventArgs e)
    {
        if (Pick.Folder() is { } folder) MergerOutput.Text = folder;
    }

    private async void OnMergerStart(object sender, RoutedEventArgs e)
    {
        if (_mergeCuePath.Length == 0) return;
        MergerSuccess.Text = string.Empty;
        MergerProgress.Value = 0;
        MergerProgress.Visibility = Visibility.Visible;
        MergerStart.IsEnabled = false;
        var cue = _mergeCuePath;
        var output = MergerOutput.Text;

        await Guard(async () =>
        {
            var lastShown = -1;
            var result = await Task.Run(() => BinMerger.MergeBins(cue, output.Length > 0 ? output : null, pct =>
            {
                // One UI update per percent is plenty
                var whole = (int)pct;
                if (whole == lastShown) return;
                lastShown = whole;
                Dispatcher.BeginInvoke(() => MergerProgress.Value = pct);
            }));
            MergerSuccess.Text = Loc.Instance.Format("binMergerSuccess", ("filename", Path.GetFileName(result.MergedBinPath)));
        });

        MergerStart.IsEnabled = true;
    }

    // ================= 4 · Header Remover =================

    private string _romPath = string.Empty;

    private void SelectRom(string path)
    {
        _romPath = path;
        HeaderRom.Text = path;
        HeaderSuccess.Text = string.Empty;

        HeaderInfo? info = null;
        try
        {
            info = HeaderRemover.DetectHeader(path);
        }
        catch
        {
            // Unreadable file: treated as unsupported
        }

        HeaderInfoCard.Visibility = info != null ? Visibility.Visible : Visibility.Collapsed;
        HeaderNone.Visibility = info is { HasHeader: true } ? Visibility.Collapsed : Visibility.Visible;
        HeaderStart.IsEnabled = info is { HasHeader: true };
        if (info == null) return;

        HeaderSystem.Text = $"{Loc.Instance["headerRemoverSystem"]}: {info.System}";
        HeaderFound.Text = info.HasHeader
            ? $"Header: ✅ {Loc.Instance["headerRemoverFound"]} ({info.HeaderSize} bytes)"
            : $"Header: ❌ {Loc.Instance["headerRemoverNotFound"]}";
        HeaderFound.Foreground = info.HasHeader ? Ui.Brush("Ok") : Ui.Brush("Text2");
        HeaderConfidence.Text = $"{Loc.Instance["headerRemoverConfidence"]}: {info.Confidence}";
    }

    private void OnHeaderPickRom(object sender, RoutedEventArgs e)
    {
        if (Pick.File(HeaderExtensions) is { } path) SelectRom(path);
    }

    private void OnHeaderDrop(object sender, DragEventArgs e)
    {
        if (Pick.Dropped(e).FirstOrDefault(p => HasExtension(p, HeaderExtensions)) is { } path) SelectRom(path);
    }

    private async void OnHeaderStart(object sender, RoutedEventArgs e)
    {
        if (_romPath.Length == 0) return;
        HeaderSuccess.Text = string.Empty;
        var rom = _romPath;
        var backup = HeaderBackup.IsChecked == true;

        var done = await Guard(async () =>
        {
            var clean = await Task.Run(() => HeaderRemover.RemoveHeader(rom, backup: backup));
            HeaderSuccess.Text = Loc.Instance.Format("headerRemoverSuccess", ("filename", Path.GetFileName(clean)));
        });

        if (done)
        {
            var message = HeaderSuccess.Text;
            SelectRom(rom); // the file no longer has a header
            HeaderSuccess.Text = message;
        }
    }

    // ================= 5 · CUE Editor =================

    private string? _editCuePath;
    private bool _loadingCue;

    private void OpenCue(string path)
    {
        try
        {
            _loadingCue = true;
            CueEditText.Text = File.ReadAllText(path);
            _editCuePath = path;
            CueEditPath.Text = path;
            CueEditSave.IsEnabled = false;
        }
        catch (Exception e)
        {
            AppDialog.ShowError(OpenRomError.FileNotFound, e.Message);
        }
        finally
        {
            _loadingCue = false;
        }
    }

    private void OnCueEditOpen(object sender, RoutedEventArgs e)
    {
        if (Pick.File("cue") is { } path) OpenCue(path);
    }

    private void OnCueEditDrop(object sender, DragEventArgs e)
    {
        if (Pick.Dropped(e).FirstOrDefault(p => HasExtension(p, ["cue"])) is { } path) OpenCue(path);
    }

    private void OnCueEditChanged(object sender, TextChangedEventArgs e)
    {
        CueEditPlaceholder.Visibility = CueEditText.Text.Length == 0 && _editCuePath == null
            ? Visibility.Visible
            : Visibility.Collapsed;
        if (!_loadingCue && _editCuePath != null) CueEditSave.IsEnabled = true;
    }

    private void OnCueEditSave(object sender, RoutedEventArgs e)
    {
        if (_editCuePath == null) return;
        try
        {
            File.WriteAllText(_editCuePath, CueEditText.Text);
            CueEditSave.IsEnabled = false;
            MainWindow.ShowSnackbar($"Saved {Path.GetFileName(_editCuePath)}");
        }
        catch (Exception ex)
        {
            AppDialog.ShowError(OpenRomError.PermissionDenied, ex.Message);
        }
    }

    // ================= 6 · ROM Renamer =================

    private List<DatInfo> _dats = [];
    private string? _renameFolder;
    private bool _renamerBusy;

    private void LoadDats()
    {
        try
        {
            _dats = RomRenamer.ListDats();
        }
        catch
        {
            _dats = [];
        }
        DatList.ItemsSource = _dats.Select(d => new DatRow(d.Name, $"{d.Source} · {d.GameCount} games", d.StoredPath!)).ToList();
        DatEmpty.Visibility = _dats.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        RefreshRenamer();
    }

    private void RefreshRenamer()
    {
        var ready = !_renamerBusy && _dats.Count > 0 && _renameFolder != null;
        RenamerScan.IsEnabled = ready;
        RenamerRename.IsEnabled = ready && RenamerResults.Items.Count > 0;
        RenamerRenameText.Text = RenamerDryRun.IsChecked == true ? "Preview Rename" : "Rename";
    }

    private void OnDatImport(object sender, RoutedEventArgs e)
    {
        if (Pick.File("dat", "xml") is not { } path) return;
        try
        {
            RomRenamer.ImportDat(path);
            LoadDats();
            RenamerStatus.Text = "DAT imported successfully";
        }
        catch (Exception ex)
        {
            RenamerStatus.Text = $"Import failed: {ex.Message}";
        }
    }

    private void OnDatRemove(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is DatRow row)
        {
            RomRenamer.RemoveDat(row.StoredPath);
            LoadDats();
        }
    }

    private void OnRenamerPickFolder(object sender, RoutedEventArgs e)
    {
        if (Pick.Folder() is not { } folder) return;
        _renameFolder = folder;
        RenamerFolder.Text = folder;
        RenamerResults.ItemsSource = null;
        RenamerSummary.Visibility = Visibility.Collapsed;
        RefreshRenamer();
    }

    private void OnRenamerDryRunClick(object sender, RoutedEventArgs e) => RefreshRenamer();

    private async void OnRenamerScan(object sender, RoutedEventArgs e) => await ScanRomsAsync();

    private async Task<List<RomScanResult>?> ScanRomsAsync()
    {
        if (_renameFolder == null || _dats.Count == 0) return null;

        _renamerBusy = true;
        RefreshRenamer();
        RenamerStatus.Text = "Scanning...";
        RenamerResults.ItemsSource = null;

        List<RomScanResult>? results = null;
        try
        {
            var folder = _renameFolder;
            var datPaths = _dats.Select(d => d.StoredPath!).ToList();
            results = await Task.Run(() => RomRenamer.ScanFolder(folder, datPaths));

            RenamerResults.ItemsSource = results.Select(r =>
            {
                var willRename = r.Matched && r.SuggestedFileName != r.FileName;
                return new ResultRow(
                    r.Matched ? "" : "",
                    r.Matched ? Brushes.LimeGreen : Brushes.Gray,
                    r.FileName,
                    willRename ? $"→ {r.SuggestedFileName}" : string.Empty,
                    FontWeights.Normal);
            }).ToList();

            var matched = results.Count(r => r.Matched);
            RenamerSummary.Text = $"Results: {matched} matched · {results.Count - matched} unmatched";
            RenamerSummary.Visibility = Visibility.Visible;
            RenamerStatus.Text = string.Empty;
        }
        catch (Exception ex)
        {
            RenamerStatus.Text = $"Scan failed: {ex.Message}";
        }

        _renamerBusy = false;
        RefreshRenamer();
        return results;
    }

    private async void OnRenamerRename(object sender, RoutedEventArgs e)
    {
        var dryRun = RenamerDryRun.IsChecked == true;
        var scan = await ScanRomsAsync();
        if (scan == null) return;

        RenamerStatus.Text = dryRun ? "Simulating..." : "Renaming...";
        try
        {
            var renames = await Task.Run(() => RomRenamer.RenameRoms(scan, dryRun));
            var count = renames.Count(r => r.Success);
            var failed = renames.Count - count;

            if (!dryRun) await ScanRomsAsync();
            RenamerStatus.Text = dryRun
                ? $"{count} files would be renamed (dry run)"
                : $"{count} files renamed successfully" + (failed > 0 ? $" · {failed} failed" : string.Empty);
        }
        catch (Exception ex)
        {
            RenamerStatus.Text = $"Rename failed: {ex.Message}";
        }
    }

    // ================= 7 · 1G1R Cleaner =================

    private readonly List<string> _regionPriority = ["USA", "EUR", "JPN", "World"];
    private readonly ObservableCollection<RegionRow> _regionRows = [];
    private string? _cleanFolder;

    private void RefreshRegions()
    {
        _regionRows.Clear();
        for (var i = 0; i < _regionPriority.Count; i++)
        {
            _regionRows.Add(new RegionRow(i + 1, _regionPriority[i], i > 0, i < _regionPriority.Count - 1));
        }
    }

    private void OnCleanerMoveRegion(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        if (button.DataContext is not RegionRow row) return;

        var from = row.Number - 1;
        var to = from + int.Parse((string)button.Tag);
        if (to < 0 || to >= _regionPriority.Count) return;

        (_regionPriority[from], _regionPriority[to]) = (_regionPriority[to], _regionPriority[from]);
        RefreshRegions();
    }

    private void OnCleanerPickFolder(object sender, RoutedEventArgs e)
    {
        if (Pick.Folder() is not { } folder) return;
        _cleanFolder = folder;
        CleanerFolder.Text = folder;
        CleanerStart.IsEnabled = true;
    }

    private void OnCleanerDryRunClick(object sender, RoutedEventArgs e) =>
        CleanerStartText.Text = CleanerDryRun.IsChecked == true ? "Preview Collection" : "Process Collection";

    private async void OnCleanerStart(object sender, RoutedEventArgs e)
    {
        if (_cleanFolder == null) return;

        var dryRun = CleanerDryRun.IsChecked == true;
        if (!dryRun)
        {
            var answer = AppDialog.Show(
                "1G1R Collection Cleaner",
                $"Duplicates will be moved to:\n{Path.Combine(_cleanFolder, "_duplicates")}",
                icon: "",
                buttons: [new DialogButton("cancel", "Cancel"), new DialogButton("go", "Process Collection", Primary: true)]);
            if (answer != "go") return;
        }

        CleanerStart.IsEnabled = false;
        CleanerStatus.Text = dryRun ? "Simulating 1G1R filter..." : "Cleaning duplicates...";
        CleanerStats.Visibility = Visibility.Collapsed;
        CleanerResults.ItemsSource = null;

        try
        {
            var folder = _cleanFolder;
            var priority = _regionPriority.ToList();
            var summary = await Task.Run(() => OneGOneR.Filter(folder, priority, dryRun));

            CleanerTotal.Text = summary.TotalFiles.ToString();
            CleanerKept.Text = summary.KeptCount.ToString();
            CleanerMoved.Text = summary.MovedCount.ToString();
            CleanerStats.Visibility = Visibility.Visible;
            CleanerResults.ItemsSource = summary.Results.Select(r => new ResultRow(
                r.IsWinner ? "" : "",
                r.IsWinner ? Ui.Brush("Ok") : Brushes.Orange,
                r.FileName,
                r.IsWinner ? $"Kept ({r.CleanTitle})" : "Duplicate -> _duplicates/",
                r.IsWinner ? FontWeights.Bold : FontWeights.Normal)).ToList();

            CleanerStatus.Text = dryRun
                ? $"{summary.MovedCount} duplicates would be moved to _duplicates/"
                : $"{summary.MovedCount} duplicates moved to _duplicates/";
        }
        catch (Exception ex)
        {
            CleanerStatus.Text = $"Error: {ex.Message}";
        }

        CleanerStart.IsEnabled = true;
    }

    // ================= Row models =================

    private sealed record NumberedRow(int Number, string Name, string Path);

    private sealed record DatRow(string Name, string Summary, string StoredPath);

    private sealed record RegionRow(int Number, string Name, bool CanMoveUp, bool CanMoveDown);

    private sealed record ResultRow(string Glyph, Brush GlyphBrush, string File, string Detail, FontWeight Weight)
    {
        public bool HasDetail => Detail.Length > 0;
    }

    private sealed class QueueItem(string filePath) : ObservableObject
    {
        private string _status = "Queued";
        private double _progress;

        public string FilePath { get; } = filePath;
        public string FileName => Path.GetFileName(FilePath);
        public string? Error { get; set; }

        /// <summary>Queued | Compressing | Extracting | Done | Failed | Skipped</summary>
        public string Status
        {
            get => _status;
            set
            {
                _status = value;
                Raise();
                Raise(nameof(StatusText));
                Raise(nameof(StatusBrush));
                Raise(nameof(IsBusy));
            }
        }

        public double Progress
        {
            get => _progress;
            set => Set(ref _progress, value);
        }

        public bool IsBusy => Status is "Compressing" or "Extracting";

        public string StatusText => Status switch
        {
            "Skipped" => Loc.Instance["compressorSkipped"],
            "Failed" when !string.IsNullOrEmpty(Error) => $"Failed: {Error}",
            _ => Status,
        };

        public Brush StatusBrush => Status switch
        {
            "Done" => Ui.Brush("Ok"),
            "Failed" => Ui.Brush("Danger"),
            "Skipped" => Brushes.Orange,
            _ => Ui.Brush("Text2"),
        };

        public void MarkSkipped()
        {
            Progress = 100;
            Status = "Skipped";
        }
    }
}
