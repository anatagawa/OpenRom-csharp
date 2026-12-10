// OpenROM — Universal ROM Compression Suite
// C# port of the Flutter GUI by M5 Dev | GPL v3

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using OpenRom.Core;
using OpenRom.Gui.Services;

namespace OpenRom.Gui.Views;

/// <summary>Conversion defaults, language, themes and the opt-in online features.</summary>
public partial class SettingsView : UserControl
{
    private readonly string _currentVersion = VersionReader.ReadAppVersion();
    private string _releaseUrl = string.Empty;
    private bool _loading = true;

    public SettingsView()
    {
        InitializeComponent();

        LanguageBox.ItemsSource = Loc.SupportedLanguages;
        LanguageBox.SelectedValue = Loc.Instance.Language;

        SelectChip(FormatChips, Prefs.GetString("default_format") ?? "CHD");
        SelectChip(CompressionChips, Prefs.GetString("default_compression") ?? "Normal");
        // "vorbis" is what the option was called before it became the compatibility mode
        SelectChip(CodecChips, Prefs.GetString("cd_audio_codec") switch
        {
            "compat" or "vorbis" => "compat",
            "lossy" => "lossy",
            _ => "flac",
        });
        VerifySwitch.IsChecked = Prefs.GetBool("verify_conversion");
        SameFolderCheck.IsChecked = Prefs.GetBool("same_folder", true);
        OutputBox.Text = Prefs.GetString("output_dir") ?? string.Empty;
        AutoUpdateSwitch.IsChecked = Prefs.GetBool(OnlinePrefs.AutoUpdateEnabled);
        RaSwitch.IsChecked = Prefs.GetBool(OnlinePrefs.RaEnabled);
        RaUsernameBox.Text = Prefs.GetString(OnlinePrefs.RaUsername) ?? string.Empty;
        RaApiKeyBox.Password = Prefs.GetString(OnlinePrefs.RaApiKey) ?? string.Empty;
        _loading = false;

        UpdateVisibility();
        BuildThemeGrid();
        ThemeService.Instance.Changed += BuildThemeGrid;

        if (AutoUpdateSwitch.IsChecked == true)
        {
            Loaded += async (_, _) => await CheckForUpdateAsync(silent: true);
        }
    }

    private static void SelectChip(Panel chips, string value)
    {
        foreach (var chip in chips.Children.OfType<RadioButton>())
        {
            chip.IsChecked = (string)chip.Tag == value;
        }
    }

    private static string SelectedChip(Panel chips, string fallback) =>
        chips.Children.OfType<RadioButton>().FirstOrDefault(c => c.IsChecked == true)?.Tag as string ?? fallback;

    private void UpdateVisibility()
    {
        OutputRow.Visibility = SameFolderCheck.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;
        RaPanel.Visibility = RaSwitch.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (OutputBox.Text.Length == 0) OutputBox.Text = "Select directory...";
    }

    private void Save()
    {
        if (_loading) return;
        Prefs.Set("default_format", SelectedChip(FormatChips, "CHD"));
        Prefs.Set("default_compression", SelectedChip(CompressionChips, "Normal"));
        Prefs.Set("cd_audio_codec", SelectedChip(CodecChips, "flac"));
        Prefs.Set("verify_conversion", VerifySwitch.IsChecked == true);
        Prefs.Set("same_folder", SameFolderCheck.IsChecked == true);
        Prefs.Set(OnlinePrefs.AutoUpdateEnabled, AutoUpdateSwitch.IsChecked == true);
        Prefs.Set(OnlinePrefs.RaEnabled, RaSwitch.IsChecked == true);
        Prefs.Set(OnlinePrefs.RaUsername, RaUsernameBox.Text.Trim());
        Prefs.Set(OnlinePrefs.RaApiKey, RaApiKeyBox.Password.Trim());
        UpdateVisibility();
    }

    private void OnChipClick(object sender, RoutedEventArgs e) => Save();

    private void OnSettingChanged(object sender, RoutedEventArgs e) => Save();

    private void OnLanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading && LanguageBox.SelectedValue is string code) Loc.Instance.Language = code;
    }

    private void OnPickOutputClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog();
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

        OutputBox.Text = dialog.FolderName;
        SameFolderCheck.IsChecked = false;
        Prefs.Set("output_dir", dialog.FolderName);
        Save();
    }

    private void OnSaveRaClick(object sender, RoutedEventArgs e)
    {
        Save();
        MainWindow.ShowSnackbar("RetroAchievements credentials saved");
    }

    // ---- Themes ----

    private void BuildThemeGrid()
    {
        ThemeGrid.Children.Clear();
        var current = ThemeService.Instance.Current;

        foreach (var theme in ThemeService.Instance.Available)
        {
            var selected = theme.Name == current.Name;

            var dots = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            foreach (var color in new[] { theme.Accent, theme.Surface, theme.TerminalText })
            {
                dots.Children.Add(new System.Windows.Shapes.Ellipse
                {
                    Width = 16,
                    Height = 16,
                    Margin = new Thickness(0, 0, 6, 0),
                    Fill = new SolidColorBrush(color),
                });
            }

            var tile = new Border
            {
                Margin = new Thickness(8),
                Padding = new Thickness(14, 16, 14, 16),
                Background = new SolidColorBrush(theme.Background),
                BorderBrush = selected ? new SolidColorBrush(current.Accent) : new SolidColorBrush(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF)),
                BorderThickness = new Thickness(selected ? 2 : 1),
                CornerRadius = new CornerRadius(theme.BorderRadius),
                Cursor = Cursors.Hand,
                Child = new StackPanel
                {
                    Children =
                    {
                        new TextBlock
                        {
                            Text = theme.Name,
                            Foreground = new SolidColorBrush(theme.TextPrimary),
                            FontWeight = FontWeights.Bold,
                            FontSize = 14,
                        },
                        dots,
                    },
                },
            };
            tile.MouseLeftButtonUp += (_, _) => ThemeService.Instance.SetTheme(theme);
            ThemeGrid.Children.Add(tile);
        }
    }

    // ---- Update check ----

    private async void OnCheckUpdateClick(object sender, RoutedEventArgs e) => await CheckForUpdateAsync(silent: false);

    private async Task CheckForUpdateAsync(bool silent)
    {
        DownloadButton.Visibility = Visibility.Collapsed;
        UpdateStatus.Foreground = Ui.Brush("Text2");
        UpdateStatus.Text = silent ? string.Empty : "…";

        var result = await OnlineServices.CheckForUpdateAsync(_currentVersion);

        if (result.Error.Length > 0)
        {
            if (silent) return;
            UpdateStatus.Foreground = Ui.Brush("Danger");
            UpdateStatus.Text = "Error checking for updates";
        }
        else if (result.HasUpdate)
        {
            _releaseUrl = result.ReleaseUrl ?? string.Empty;
            UpdateStatus.Foreground = Ui.Brush("Accent");
            UpdateStatus.Text = Loc.Instance.Format("autoUpdateAvailable", ("version", result.LatestVersion ?? string.Empty));
            DownloadButton.Visibility = _releaseUrl.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        else if (!silent)
        {
            UpdateStatus.Foreground = Ui.Brush("Ok");
            UpdateStatus.Text = Loc.Instance.Format("autoUpdateUpToDate", ("version", _currentVersion));
        }
    }

    private void OnDownloadClick(object sender, RoutedEventArgs e) => Ui.OpenUrl(_releaseUrl);
}
