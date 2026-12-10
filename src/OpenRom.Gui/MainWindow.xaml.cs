// OpenROM — Universal ROM Compression Suite
// C# port of the Flutter GUI by M5 Dev | GPL v3

using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using OpenRom.Core;
using OpenRom.Gui.Dialogs;
using OpenRom.Gui.Models;
using OpenRom.Gui.Services;
using OpenRom.Gui.ViewModels;

namespace OpenRom.Gui;

public partial class MainWindow : Window
{
    private readonly HomeViewModel _home = new();
    private readonly DispatcherTimer _snackbarTimer = new() { Interval = TimeSpan.FromSeconds(3.5) };

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _home;
        Home.DataContext = _home;

        _home.PromptMedia = job => AppDialog.Show(
            "Unrecognized Media Type",
            $"Unrecognized Media Type: Is this game a CD or DVD?\n\nFile: {job.FileName}",
            buttons: [new DialogButton("cd", "CD"), new DialogButton("dvd", "DVD", Primary: true)]);

        _snackbarTimer.Tick += (_, _) =>
        {
            _snackbarTimer.Stop();
            Snackbar.Visibility = Visibility.Collapsed;
        };

        SourceInitialized += (_, _) => Ui.ApplyTitleBarTheme(this);
        ThemeService.Instance.Changed += () => Ui.ApplyTitleBarTheme(this);
        Loc.Instance.PropertyChanged += (_, _) => ApplyFlowDirection();
        ApplyFlowDirection();
    }

    private void ApplyFlowDirection() =>
        FlowDirection = Loc.Instance.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

    /// <summary>Shows a short message at the bottom of the window.</summary>
    public static void ShowSnackbar(string message)
    {
        if (Application.Current.MainWindow is not MainWindow window) return;
        window.SnackbarText.Text = message;
        window.Snackbar.Visibility = Visibility.Visible;
        window._snackbarTimer.Stop();
        window._snackbarTimer.Start();
    }

    public void Navigate(int index)
    {
        if (index >= 0 && index < Nav.Children.Count)
        {
            ((RadioButton)Nav.Children[index]).IsChecked = true;
        }
    }

    private void OnNavChecked(object sender, RoutedEventArgs e)
    {
        if (Pages == null) return; // raised while the XAML is still loading
        var index = int.Parse((string)((RadioButton)sender).Tag);
        for (var i = 0; i < Pages.Children.Count; i++)
        {
            Pages.Children[i].Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void OnBrowseClick(object sender, RoutedEventArgs e)
    {
        Navigate(0);
        var dialog = new OpenFileDialog { Multiselect = true, CheckFileExists = true };
        if (dialog.ShowDialog(this) == true)
        {
            _home.AddFilesFromPaths(dialog.FileNames);
        }
    }

    private async void OnConvertClick(object sender, RoutedEventArgs e)
    {
        Navigate(0);
        await _home.StartConversionAsync();
    }

    /// <summary>Queues files and optionally converts them (screenshot mode).</summary>
    public async Task AddAndConvertAsync(IReadOnlyList<string> files, bool convert)
    {
        _home.AddFilesFromPaths(files);
        if (convert) await _home.StartConversionAsync();
    }

    /// <summary>Fills the queue with sample entries (screenshots only).</summary>
    public void LoadDemoContent()
    {
        (string Name, string Format, string Platform, long Size, JobStatus Status, double Progress)[] samples =
        [
            ("Gran Turismo 4 (USA).iso", "ISO", "PS2", 4_390_000_000, JobStatus.Done, 100),
            ("Crazy Taxi (USA).gdi", "GDI", "Dreamcast", 1_180_000_000, JobStatus.Converting, 42.5),
            ("Metroid Prime (Europe).iso", "ISO", "GameCube", 1_459_978_240, JobStatus.Queued, 0),
            ("Final Fantasy VII (Disc 1).bin", "BIN", "PS1", 747_435_024, JobStatus.Failed, 0),
        ];

        foreach (var s in samples)
        {
            var rom = new DetectionResult
            {
                Format = s.Format,
                Platform = s.Platform,
                SizeBytes = s.Size,
                SizeStr = $"{s.Size / (1024.0 * 1024 * 1024):F1} GB",
                ValidTargets = Detector.GetValidTargets(s.Format),
                BadgeColor = Detector.GetBadgeColor(s.Format),
                FileName = s.Name,
            };
            var job = new JobItem(rom) { Progress = s.Progress, Status = s.Status };
            if (s.Status == JobStatus.Queued) job.EstimatedOutputSize = JobItem.EstimateSize(s.Size, "CHD", "Normal");
            _home.Jobs.Add(job);
        }

        _home.ShowTerminal = true;
        Home.AppendLog("[START] Batch conversion started");
        Home.AppendLog("[CHD] Crazy Taxi (USA).gdi → Crazy Taxi (USA).chd");
        Home.AppendLog("  cmd: chdman.exe createcd -i Crazy Taxi (USA).gdi -o Crazy Taxi (USA).chd --compression cdlz,cdfl");
        Home.AppendLog("  Compressing, 42.5% complete... (ratio=61.2%)");
    }
}
