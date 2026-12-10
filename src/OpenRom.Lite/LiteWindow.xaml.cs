// OpenROM Lite — CHD converter
// Built on the C# port of OpenROM by M5 Dev | GPL v3

using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using OpenRom.Core;
using OpenRom.Gui.Dialogs;
using OpenRom.Gui.Services;
using OpenRom.Gui.ViewModels;

namespace OpenRom.Lite;

/// <summary>Single window: disc images go to CHD, CHD files go back to disc images.</summary>
public partial class LiteWindow : Window
{
    /// <summary>What chdman can turn into a CHD, plus CHD itself for the way back.</summary>
    private static readonly string[] AcceptedFormats = ["CUE", "TOC", "BIN", "ISO", "GDI", "CDI", "IMG", "CHD"];

    private readonly HomeViewModel _queue = new();
    private bool _loading = true;

    public LiteWindow()
    {
        InitializeComponent();
        DataContext = _queue;
        Queue.DataContext = _queue;

        _queue.AcceptFile = rom => AcceptedFormats.Contains(rom.Format);
        _queue.ResolveInput = PreferCueSheet;
        _queue.SelectTarget = job => job.Rom.Format != "CHD" ? "CHD" : job.Rom.ChdType switch
        {
            "dvd" => "ISO",
            "gd" => "GDI",
            _ => "BIN/CUE",
        };
        _queue.PromptMedia = job => AppDialog.Show(
            "Unrecognized Media Type",
            $"Unrecognized Media Type: Is this game a CD or DVD?\n\nFile: {job.FileName}",
            buttons: [new DialogButton("cd", "CD"), new DialogButton("dvd", "DVD", Primary: true)]);

        // Settings are shared with the full application
        var codec = Prefs.GetString("cd_audio_codec") switch
        {
            "compat" or "vorbis" => "compat",
            "lossy" => "lossy",
            _ => "flac",
        };
        foreach (var chip in CodecChips.Children.OfType<RadioButton>()) chip.IsChecked = (string)chip.Tag == codec;
        VerifyCheck.IsChecked = Prefs.GetBool("verify_conversion");
        SameFolderCheck.IsChecked = Prefs.GetBool("same_folder", true);
        OutputBox.Text = Prefs.GetString("output_dir") ?? string.Empty;
        _loading = false;
        RefreshOutputRow();

        SourceInitialized += (_, _) => Ui.ApplyTitleBarTheme(this);
        ThemeService.Instance.Changed += () => Ui.ApplyTitleBarTheme(this);
        FlowDirection = Loc.Instance.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
    }

    /// <summary>
    /// A BIN described by a CUE sheet (or a cdrdao TOC) is queued through that sheet: the CHD then keeps the
    /// disc's real track layout, and dropping both files does not queue the disc twice.
    /// </summary>
    private static string PreferCueSheet(string path) =>
        Path.GetExtension(path).Equals(".bin", StringComparison.OrdinalIgnoreCase)
            ? Detector.FindCueFor(path) ?? TocSheet.FindFor(path) ?? path
            : path;

    private void RefreshOutputRow() =>
        OutputRow.Visibility = SameFolderCheck.IsChecked == true ? Visibility.Hidden : Visibility.Visible;

    private void OnOptionChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;

        var codec = CodecChips.Children.OfType<RadioButton>().FirstOrDefault(c => c.IsChecked == true)?.Tag as string;
        Prefs.Set("cd_audio_codec", codec ?? "flac");
        Prefs.Set("verify_conversion", VerifyCheck.IsChecked == true);
        Prefs.Set("same_folder", SameFolderCheck.IsChecked == true);
        RefreshOutputRow();
    }

    private void OnPickOutputClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog();
        if (dialog.ShowDialog(this) != true) return;

        OutputBox.Text = dialog.FolderName;
        Prefs.Set("output_dir", dialog.FolderName);
    }

    private void OnBrowseClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Multiselect = true,
            CheckFileExists = true,
            Filter = "Disc images and CHD|*.cue;*.toc;*.bin;*.iso;*.gdi;*.cdi;*.img;*.chd|All files|*.*",
        };
        if (dialog.ShowDialog(this) == true) _queue.AddFilesFromPaths(dialog.FileNames);
    }

    private async void OnConvertClick(object sender, RoutedEventArgs e) => await _queue.StartConversionAsync();

    // Cycles through the available themes
    private void OnThemeClick(object sender, RoutedEventArgs e)
    {
        var themes = ThemeService.Instance.Available;
        var current = themes.FindIndex(t => t.Name == ThemeService.Instance.Current.Name);
        ThemeService.Instance.SetTheme(themes[(current + 1) % themes.Count]);
    }

    /// <summary>Queues files and optionally converts them (screenshot mode).</summary>
    public async Task AddAndConvertAsync(IReadOnlyList<string> files, bool convert)
    {
        _queue.AddFilesFromPaths(files);
        if (convert) await _queue.StartConversionAsync();
    }
}
