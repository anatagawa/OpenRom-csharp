// OpenROM — Universal ROM Compression Suite
// C# port of the Flutter GUI by M5 Dev | GPL v3

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OpenRom.Core.Patching;
using OpenRom.Gui.Dialogs;
using OpenRom.Gui.Models;
using OpenRom.Gui.Services;

namespace OpenRom.Gui.Views;

/// <summary>Applies ROM patches and builds new ones from an original / modified pair.</summary>
public partial class PatcherView : UserControl
{
    public PatcherView()
    {
        InitializeComponent();
        BuildFormat.ItemsSource = PatchBuilder.Formats;
        BuildFormat.SelectedIndex = 0;
        RefreshApply();
        RefreshBuild();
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

    private static string Shown(string path) => path.Length > 0 ? path : "...";

    // ================= 0 · Apply patch =================

    private string _romPath = string.Empty;
    private string _patchPath = string.Empty;
    private string _outputPath = string.Empty;
    private bool _patching;

    private bool IsSsp => _patchPath.Length > 0 && RomPatcher.IsSspPatch(_patchPath);
    private bool IsDcp => _patchPath.EndsWith(".dcp", StringComparison.OrdinalIgnoreCase);

    private string DefaultOutput =>
        Path.Combine(
            Path.GetDirectoryName(_romPath) ?? string.Empty,
            $"{Path.GetFileNameWithoutExtension(_romPath)}_patched{Path.GetExtension(_romPath)}");

    private void RefreshApply()
    {
        if (!IsSsp && ApplySameFolder.IsChecked == true && _romPath.Length > 0)
        {
            _outputPath = DefaultOutput;
        }

        ApplyRom.Text = Shown(_romPath);
        ApplyPatch.Text = Shown(_patchPath);
        ApplyOutput.Text = Shown(_outputPath);

        var format = _patchPath.Length > 0 ? RomPatcher.FormatName(_patchPath) : null;
        ApplyFormat.Text = format ?? string.Empty;
        ApplyFormatRow.Visibility = format != null ? Visibility.Visible : Visibility.Collapsed;

        // SSP patches the BIN in place: no output file
        ApplyOutputPanel.Visibility = IsSsp ? Visibility.Collapsed : Visibility.Visible;
        ApplyWarningText.Text = IsSsp
            ? "SSP patches modify the BIN file directly. Make a backup copy before patching!"
            : "DCP patches work on an extracted disc folder: apply them from the Dreamcast screen.";
        ApplyWarning.Visibility = IsSsp || IsDcp ? Visibility.Visible : Visibility.Collapsed;

        ApplyButton.IsEnabled = !_patching && !IsDcp && _romPath.Length > 0 && _patchPath.Length > 0 &&
            (IsSsp || _outputPath.Length > 0);
    }

    private void SetApplyInputs(string? rom = null, string? patch = null)
    {
        _romPath = rom ?? _romPath;
        _patchPath = patch ?? _patchPath;
        ApplyResult.Visibility = Visibility.Collapsed;
        RefreshApply();
    }

    private void OnApplyPickRom(object sender, RoutedEventArgs e) =>
        SetApplyInputs(rom: IsSsp ? Pick.File("bin") : Pick.File());

    private void OnApplyPickPatch(object sender, RoutedEventArgs e) =>
        SetApplyInputs(patch: Pick.File([.. RomPatcher.SupportedExtensions.Order()]));

    private void OnApplyPickOutput(object sender, RoutedEventArgs e)
    {
        var suggested = _romPath.Length > 0 ? Path.GetFileName(DefaultOutput) : "patched_game";
        if (Pick.Save(suggested) is not { } path) return;

        _outputPath = path;
        ApplySameFolder.IsChecked = false;
        ApplyResult.Visibility = Visibility.Collapsed;
        RefreshApply();
    }

    private void OnApplySameFolderClick(object sender, RoutedEventArgs e) => RefreshApply();

    private void OnApplyDragEnter(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop)) ApplyDropOverlay.Visibility = Visibility.Visible;
    }

    private void OnApplyDragLeave(object sender, DragEventArgs e) => ApplyDropOverlay.Visibility = Visibility.Collapsed;

    // A dropped file is the patch when its extension says so, the ROM otherwise
    private void OnApplyDrop(object sender, DragEventArgs e)
    {
        ApplyDropOverlay.Visibility = Visibility.Collapsed;
        var paths = Pick.Dropped(e).Where(File.Exists).ToList();
        if (paths.Count == 0) return;

        SetApplyInputs(
            rom: paths.FirstOrDefault(p => !RomPatcher.IsSupportedPatch(p)),
            patch: paths.FirstOrDefault(RomPatcher.IsSupportedPatch));
    }

    private async void OnApplyClick(object sender, RoutedEventArgs e)
    {
        var (rom, patch, output) = (_romPath, _patchPath, _outputPath);
        var ssp = IsSsp;
        var ignoreChecksum = ApplyIgnoreChecksum.IsChecked == true;

        _patching = true;
        ApplyResult.Visibility = Visibility.Collapsed;
        RefreshApply();

        try
        {
            PatchReport report;
            if (ssp)
            {
                await Task.Run(() => RomPatcher.ApplySsp(patch, rom));
                report = new PatchReport("SSP");
            }
            else
            {
                report = await Task.Run(() => RomPatcher.Apply(patch, rom, output, ignoreChecksum));
            }

            ApplyResultFormat.Text = $"{Loc.Instance["patcherFormat"]}: {report.Format.ToUpperInvariant()}";
            ApplyResultPath.Text = ssp ? rom : output;
            ApplyChecks.ItemsSource = report.Checks.Select(c =>
            {
                var passed = c.Outcome == CheckOutcome.Passed;
                return new CheckRow(
                    passed ? "" : "",
                    passed ? Ui.Brush("Ok") : Ui.Brush("Text2"),
                    $"{c.Label} {Loc.Instance[passed ? "patcherChecksumPassed" : "patcherChecksumSkipped"]}");
            }).ToList();
            ApplyResult.Visibility = Visibility.Visible;
        }
        catch (PatchException ex)
        {
            AppDialog.ShowError(OpenRomError.ConversionFailed, ex.Message);
        }
        catch (Exception ex)
        {
            AppDialog.ShowError(OpenRomError.ConversionFailed, ex.ToString());
        }

        _patching = false;
        RefreshApply();
    }

    private sealed record CheckRow(string Glyph, Brush Brush, string Text);

    // ================= 1 · Build patch =================

    private string _originalPath = string.Empty;
    private string _modifiedPath = string.Empty;
    private string _buildOutput = string.Empty;
    private bool _buildOutputChosen;
    private bool _building;

    private string SelectedFormat => BuildFormat.SelectedItem as string ?? "xdelta";
    private bool BuildsFromFolders => PatchBuilder.ComparesFolders(SelectedFormat);

    private void RefreshBuild()
    {
        if (!_buildOutputChosen && _originalPath.Length > 0)
        {
            var name = Path.GetFileNameWithoutExtension(_originalPath.TrimEnd('\\', '/'));
            _buildOutput = Path.Combine(
                Path.GetDirectoryName(_originalPath.TrimEnd('\\', '/')) ?? string.Empty,
                $"{name}_patch{PatchBuilder.ExtensionFor(SelectedFormat)}");
        }

        BuildOriginalLabel.Text = BuildsFromFolders ? "Original Disc Folder (Source)" : "Original ROM (Source)";
        BuildModifiedLabel.Text = BuildsFromFolders ? "Modified Disc Folder (Target)" : "Modified ROM (Target)";
        BuildFormatHint.Text = SelectedFormat switch
        {
            "xdelta" => "Any size, smallest patches. Needs the xdelta3 tool.",
            "IPS" or "EBP" => "Classic format, files up to 16 MB, no checksum.",
            "IPS32" => "IPS with 32-bit offsets, files up to 4 GB, no checksum.",
            "BPS" or "UPS" => "Checksummed: refuses to patch the wrong ROM.",
            "PPF3" => "PlayStation disc images.",
            "APS (GBA)" => "Game Boy Advance, reversible.",
            "APS (N64)" => "Nintendo 64, checks the cartridge header.",
            "DCP" => "Dreamcast: compares two extracted disc folders.",
            _ => string.Empty,
        };

        BuildOriginal.Text = Shown(_originalPath);
        BuildModified.Text = Shown(_modifiedPath);
        BuildOutput.Text = Shown(_buildOutput);
        BuildButtonText.Text = _building ? "Creating..." : "Create Patch";
        BuildButton.IsEnabled = !_building && _originalPath.Length > 0 && _modifiedPath.Length > 0 && _buildOutput.Length > 0;
    }

    private string? PickBuildInput() => BuildsFromFolders ? Pick.Folder() : Pick.File();

    private void OnBuildPickOriginal(object sender, RoutedEventArgs e)
    {
        if (PickBuildInput() is { } path) _originalPath = path;
        BuildResult.Visibility = Visibility.Collapsed;
        RefreshBuild();
    }

    private void OnBuildPickModified(object sender, RoutedEventArgs e)
    {
        if (PickBuildInput() is { } path) _modifiedPath = path;
        BuildResult.Visibility = Visibility.Collapsed;
        RefreshBuild();
    }

    private void OnBuildFormatChanged(object sender, SelectionChangedEventArgs e)
    {
        if (BuildButton == null) return; // raised while the XAML is still loading
        BuildResult.Visibility = Visibility.Collapsed;
        RefreshBuild();
    }

    private void OnBuildPickOutput(object sender, RoutedEventArgs e)
    {
        var extension = PatchBuilder.ExtensionFor(SelectedFormat);
        var suggested = _buildOutput.Length > 0 ? Path.GetFileName(_buildOutput) : $"patch{extension}";
        if (Pick.Save(suggested, extension.TrimStart('.')) is not { } path) return;

        _buildOutput = path;
        _buildOutputChosen = true;
        BuildResult.Visibility = Visibility.Collapsed;
        RefreshBuild();
    }

    private async void OnBuildClick(object sender, RoutedEventArgs e)
    {
        var (original, modified, output, format) = (_originalPath, _modifiedPath, _buildOutput, SelectedFormat);

        _building = true;
        BuildResult.Visibility = Visibility.Collapsed;
        RefreshBuild();

        try
        {
            var report = await Task.Run(() => PatchBuilder.Build(original, modified, output, format));
            BuildResultText.Text =
                $"Format: {report.Format}\n" +
                $"Output Path: {report.OutputPath}\n" +
                $"Size: {report.OutputSizeBytes} bytes" +
                (report.ManifestPath != null ? $"\nBase ROM manifest: {report.ManifestPath}" : string.Empty);
            BuildResult.Visibility = Visibility.Visible;
        }
        catch (PatchException ex)
        {
            AppDialog.ShowError(OpenRomError.ConversionFailed, ex.Message);
        }
        catch (Exception ex)
        {
            AppDialog.ShowError(OpenRomError.ConversionFailed, ex.ToString());
        }

        _building = false;
        RefreshBuild();
    }
}
