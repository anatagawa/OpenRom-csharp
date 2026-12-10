// OpenROM — Universal ROM Compression Suite
// C# port of the Flutter GUI by M5 Dev | GPL v3

using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OpenRom.Core;
using OpenRom.Gui.Dialogs;
using OpenRom.Gui.Models;
using OpenRom.Gui.Services;

namespace OpenRom.Gui.Views;

/// <summary>Dreamcast tools: DCP patch applier, IP.BIN editor, GDI track inspector.</summary>
public partial class DreamcastView : UserControl
{
    private const int VgaFlag = 1 << 4;

    public DreamcastView()
    {
        InitializeComponent();
        RefreshDcp();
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

    private static bool HasExtension(string path, params string[] extensions) =>
        extensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    // ================= 0 · Apply DCP =================

    private string _discDir = string.Empty;
    private string _dcpPath = string.Empty;
    private string _dcpOutput = string.Empty;

    /// <summary>
    /// The patched copy cannot live inside the source disc folder, so "same folder as source"
    /// means a sibling "&lt;disc&gt;_patched" directory.
    /// </summary>
    private string DefaultDcpOutput => _discDir.Length > 0 ? $"{_discDir.TrimEnd('\\', '/')}_patched" : string.Empty;

    private void RefreshDcp()
    {
        var sameFolder = DcpSameFolder.IsChecked == true;
        DcpDisc.Text = _discDir.Length > 0 ? _discDir : "...";
        DcpFile.Text = _dcpPath.Length > 0 ? _dcpPath : "...";
        DcpOutput.Text = _dcpOutput.Length > 0 ? _dcpOutput : "...";
        DcpOutputPanel.Visibility = sameFolder ? Visibility.Collapsed : Visibility.Visible;
        DcpSameFolderHint.Text = DefaultDcpOutput.Length > 0 ? $"→ {DefaultDcpOutput}" : string.Empty;
        DcpSameFolderHint.Visibility = sameFolder && DefaultDcpOutput.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        DcpApply.IsEnabled = _dcpPath.Length > 0 && _discDir.Length > 0 && (sameFolder || _dcpOutput.Length > 0);
    }

    private void OnDcpPickDisc(object sender, RoutedEventArgs e)
    {
        if (Pick.Folder() is { } folder) _discDir = folder;
        RefreshDcp();
    }

    private void OnDcpPickFile(object sender, RoutedEventArgs e)
    {
        if (Pick.File("dcp") is { } file) _dcpPath = file;
        RefreshDcp();
    }

    private void OnDcpPickOutput(object sender, RoutedEventArgs e)
    {
        if (Pick.Folder() is { } folder) _dcpOutput = folder;
        RefreshDcp();
    }

    private void OnDcpSameFolderClick(object sender, RoutedEventArgs e) => RefreshDcp();

    private void OnDcpDrop(object sender, DragEventArgs e)
    {
        foreach (var path in Pick.Dropped(e))
        {
            if (Directory.Exists(path)) _discDir = path;
            else if (HasExtension(path, ".dcp")) _dcpPath = path;
        }
        RefreshDcp();
    }

    private async void OnDcpApply(object sender, RoutedEventArgs e)
    {
        var output = DcpSameFolder.IsChecked == true ? DefaultDcpOutput : _dcpOutput;
        var (dcp, disc) = (_dcpPath, _discDir);
        var ignoreChecksum = DcpIgnoreChecksum.IsChecked == true;

        DcpApply.IsEnabled = false;
        DcpResult.Visibility = Visibility.Collapsed;
        DcpProgress.Value = 0;
        DcpProgress.Visibility = Visibility.Visible;

        try
        {
            var patcher = new DcpPatcher(onProgress: pct => Dispatcher.BeginInvoke(() => DcpProgress.Value = pct));
            var result = await Task.Run(() => patcher.Apply(dcp, disc, output, ignoreChecksum));

            if (result.Success)
            {
                DcpResultText.Text =
                    $"Files patched: {result.FilesPatched}  |  IP.BIN replaced: {(result.IpBinReplaced ? "Yes" : "No")}";
                DcpResult.Visibility = Visibility.Visible;
                MainWindow.ShowSnackbar($"{Loc.Instance["dreamcastApplySuccess"]}  →  {output}");
            }
            else
            {
                AppDialog.ShowError(OpenRomError.ConversionFailed, result.Error);
            }
        }
        catch (Exception ex)
        {
            AppDialog.ShowError(OpenRomError.ConversionFailed, ex.Message);
        }

        DcpProgress.Visibility = Visibility.Collapsed;
        RefreshDcp();
    }

    // ================= 1 · IP.BIN editor =================

    private string _ipPath = string.Empty;
    private IpBinData? _ip;

    private bool IpFromGdi => HasExtension(_ipPath, ".gdi");

    private void SelectIp(string path)
    {
        _ipPath = path;
        _ip = null;
        IpPath.Text = path;
        IpLoad.IsEnabled = true;
        IpEditor.Visibility = Visibility.Collapsed;
    }

    private void OnIpPick(object sender, RoutedEventArgs e)
    {
        if (Pick.File("bin", "gdi") is { } path) SelectIp(path);
    }

    private void OnIpDrop(object sender, DragEventArgs e)
    {
        if (Pick.Dropped(e).FirstOrDefault(p => HasExtension(p, ".bin", ".gdi")) is { } path) SelectIp(path);
    }

    private static int PeripheralFlags(IpBinData ip) =>
        int.TryParse(ip["peripherals"].Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var flags) ? flags : 0;

    private void OnIpLoad(object sender, RoutedEventArgs e)
    {
        if (_ipPath.Length == 0) return;
        try
        {
            var ip = IpFromGdi
                ? IpBinEditor.Parse(GdiReader.ExtractIpBinFromGdi(_ipPath), _ipPath)
                : IpBinEditor.Read(_ipPath);

            IpTitle.Text = $"{ip["product_name"]} {ip["product_name_2"]}".Trim();
            IpProductNumber.Text = ip["product_number"];
            IpVersion.Text = ip["product_version"];
            IpDate.Text = ip["release_date"];
            IpJapan.IsChecked = ip.Regions?.Contains("Japan") == true;
            IpUsa.IsChecked = ip.Regions?.Contains("USA") == true;
            IpEurope.IsChecked = ip.Regions?.Contains("Europe") == true;
            IpVga.IsChecked = (PeripheralFlags(ip) & VgaFlag) != 0;

            _ip = ip;
            IpGdiHint.Visibility = IpFromGdi ? Visibility.Visible : Visibility.Collapsed;
            IpEditor.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            AppDialog.ShowError(OpenRomError.ConversionFailed, ex.Message);
        }
    }

    private void OnIpRegionFree(object sender, RoutedEventArgs e) =>
        IpJapan.IsChecked = IpUsa.IsChecked = IpEurope.IsChecked = true;

    private void OnIpSave(object sender, RoutedEventArgs e)
    {
        if (_ip == null) return;

        var output = _ipPath;
        if (IpFromGdi)
        {
            if (Pick.Save("IP.BIN", "bin") is not { } chosen) return;
            output = chosen;
        }

        try
        {
            var title = IpTitle.Text;
            if (title.Length > 0)
            {
                _ip["product_name"] = title.Length > 16 ? title[..16] : title;
                _ip["product_name_2"] = title.Length > 16 ? title[16..Math.Min(title.Length, 32)] : string.Empty;
            }
            _ip["product_number"] = IpProductNumber.Text;
            _ip["product_version"] = IpVersion.Text;
            _ip["release_date"] = IpDate.Text;

            List<string> regions = [];
            if (IpJapan.IsChecked == true) regions.Add("Japan");
            if (IpUsa.IsChecked == true) regions.Add("USA");
            if (IpEurope.IsChecked == true) regions.Add("Europe");
            // Like the original, an empty selection leaves the region code as it is
            _ip.Regions = regions.Count > 0 ? regions : null;

            var flags = PeripheralFlags(_ip);
            flags = IpVga.IsChecked == true ? flags | VgaFlag : flags & ~VgaFlag;
            _ip["peripherals"] = flags.ToString("X8", CultureInfo.InvariantCulture);

            IpBinEditor.Write(_ip, output);
            MainWindow.ShowSnackbar(Loc.Instance["dreamcastIpbinSaveSuccess"]);
        }
        catch (Exception ex)
        {
            AppDialog.ShowError(OpenRomError.ConversionFailed, ex.Message);
        }
    }

    // ================= 2 · GDI info =================

    private string _gdiPath = string.Empty;

    private void SelectGdi(string path)
    {
        _gdiPath = path;
        GdiPath.Text = path;
        GdiLoad.IsEnabled = true;
        GdiTable.Visibility = Visibility.Collapsed;
    }

    private void OnGdiPick(object sender, RoutedEventArgs e)
    {
        if (Pick.File("gdi") is { } path) SelectGdi(path);
    }

    private void OnGdiDrop(object sender, DragEventArgs e)
    {
        if (Pick.Dropped(e).FirstOrDefault(p => HasExtension(p, ".gdi")) is { } path) SelectGdi(path);
    }

    private void OnGdiLoad(object sender, RoutedEventArgs e)
    {
        if (_gdiPath.Length == 0) return;
        try
        {
            var tracks = GdiReader.ParseGdi(_gdiPath);
            GdiTracks.ItemsSource = tracks.Select(t => new TrackRow(
                t.Number,
                t.Lba,
                Loc.Instance[t.IsData ? "dreamcastGdiData" : "dreamcastGdiAudio"],
                t.IsData ? Ui.Brush("Accent") : new SolidColorBrush(Color.FromRgb(0x3F, 0x51, 0xB5)),
                t.SectorSize,
                Path.GetFileName(t.FileName),
                t.FileSize > 0 ? $"{t.FileSize / (1024.0 * 1024.0):F1} MB" : "—")).ToList();
            GdiTable.Visibility = tracks.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (tracks.Count == 0) MainWindow.ShowSnackbar("No tracks found in this GDI.");
        }
        catch (Exception ex)
        {
            AppDialog.ShowError(OpenRomError.ConversionFailed, ex.Message);
        }
    }

    private sealed record TrackRow(int Number, int Lba, string Type, Brush TypeBrush, int SectorSize, string File, string Size);
}
