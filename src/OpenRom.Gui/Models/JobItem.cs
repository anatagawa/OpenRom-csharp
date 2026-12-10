// OpenROM — Universal ROM Compression Suite
// C# port of the Flutter GUI by M5 Dev | GPL v3

using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using OpenRom.Core;
using OpenRom.Gui.Services;

namespace OpenRom.Gui.Models;

public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Raise([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Raise(name);
        return true;
    }
}

public enum JobStatus
{
    Queued,
    Converting,
    Done,
    Failed,
}

/// <summary>One file of the conversion queue, as shown by a ROM card.</summary>
public sealed class JobItem : ObservableObject
{
    private static readonly Brush DoneBrush = Frozen(Color.FromRgb(0x69, 0xF0, 0xAE));
    private static readonly Brush FailedBrush = Frozen(Color.FromRgb(0xFF, 0x52, 0x52));
    private static readonly Brush WarnBrush = Frozen(Color.FromRgb(0xFF, 0xD7, 0x40));

    private string _targetFormat;
    private JobStatus _status = JobStatus.Queued;
    private double _progress;
    private string? _estimatedOutputSize;
    private string _raText = string.Empty;
    private Brush _raBrush = Brushes.Transparent;

    public JobItem(DetectionResult rom)
    {
        Rom = rom;
        _targetFormat = rom.ValidTargets.Count > 0 ? rom.ValidTargets[0] : "CHD";
    }

    public DetectionResult Rom { get; }
    public string FileName => Rom.FileName ?? string.Empty;
    public string Platform => Rom.Platform;

    /// <summary>Updates the system once it is known (a CHD is identified in the background).</summary>
    public void SetPlatform(string platform)
    {
        Rom.Platform = platform;
        Raise(nameof(Platform));
        Raise(nameof(CardBrush));
    }
    public string SizeStr => Rom.SizeStr;

    public string Compression { get; set; } = "Normal";
    public bool Verify { get; set; }
    public string? Media { get; set; }
    public string? AudioCodec { get; set; } = "flac";
    public List<string> Logs { get; } = [];
    public string? ErrorMessage { get; set; }
    public OpenRomError? Error { get; set; }

    public string TargetFormat
    {
        get => _targetFormat;
        set
        {
            if (Set(ref _targetFormat, value)) Raise(nameof(BadgeText));
        }
    }

    public JobStatus Status
    {
        get => _status;
        set
        {
            if (!Set(ref _status, value)) return;
            Raise(nameof(StatusText));
            Raise(nameof(StatusBrush));
            Raise(nameof(IsConverting));
            Raise(nameof(IsFailed));
            Raise(nameof(EstimateVisibility));
        }
    }

    public double Progress
    {
        get => _progress;
        set
        {
            if (Set(ref _progress, value)) Raise(nameof(StatusText));
        }
    }

    public string? EstimatedOutputSize
    {
        get => _estimatedOutputSize;
        set
        {
            if (Set(ref _estimatedOutputSize, value))
            {
                Raise(nameof(EstimateText));
                Raise(nameof(EstimateVisibility));
            }
        }
    }

    public string RaText
    {
        get => _raText;
        private set
        {
            if (Set(ref _raText, value)) Raise(nameof(RaVisibility));
        }
    }

    public Brush RaBrush
    {
        get => _raBrush;
        private set => Set(ref _raBrush, value);
    }

    public bool IsConverting => Status == JobStatus.Converting;
    public bool IsFailed => Status == JobStatus.Failed;
    public string BadgeText => $"{Rom.Format} → {TargetFormat}";
    public Brush BadgeBrush => Frozen(ThemeConfig.Hex(Rom.BadgeColor, ThemeService.Instance.Current.Accent));
    public string EstimateText => $"Est. output: {EstimatedOutputSize}";
    public Visibility RaVisibility => RaText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    public Visibility EstimateVisibility =>
        !string.IsNullOrEmpty(EstimatedOutputSize) && Status == JobStatus.Queued
            ? Visibility.Visible
            : Visibility.Collapsed;

    public string StatusText => Status switch
    {
        JobStatus.Queued => Loc.Instance["statusWaiting"],
        JobStatus.Converting =>
            $"{Loc.Instance["statusConverting"]} {Progress.ToString("F1", CultureInfo.InvariantCulture)}%",
        JobStatus.Done => $"✅ {Loc.Instance["statusDone"]}",
        _ => $"❌ {Loc.Instance["statusFailed"]}",
    };

    public Brush StatusBrush => Status switch
    {
        JobStatus.Failed => FailedBrush,
        JobStatus.Done => DoneBrush,
        _ => (Brush)Application.Current.Resources["Text2"],
    };

    /// <summary>Per-platform card gradient.</summary>
    public Brush CardBrush
    {
        get
        {
            var p = Platform.ToUpperInvariant();
            var theme = ThemeService.Instance.Current;
            var (from, to) =
                p.Contains("PS1") ? (ThemeConfig.Hex("#2d3748"), ThemeConfig.Hex("#1a202c")) :
                p.Contains("PS2") ? (ThemeConfig.Hex("#1e3a8a"), ThemeConfig.Hex("#3b0764")) :
                p.Contains("GAMECUBE") || p.Contains("GC") ? (ThemeConfig.Hex("#4c1d95"), ThemeConfig.Hex("#1e1b4b")) :
                p.Contains("XBOX") ? (ThemeConfig.Hex("#14532d"), ThemeConfig.Hex("#052e16")) :
                p.Contains("PSP") ? (ThemeConfig.Hex("#0891b2"), ThemeConfig.Hex("#164e63")) :
                p.Contains("DREAMCAST") ? (ThemeConfig.Hex("#c2410c"), ThemeConfig.Hex("#431407")) :
                (theme.CardBg, theme.Surface);

            var brush = new LinearGradientBrush(from, to, new Point(0, 0.5), new Point(1, 0.5));
            brush.Freeze();
            return brush;
        }
    }

    /// <summary>Re-evaluates everything that depends on the theme or the language.</summary>
    public void RefreshAppearance()
    {
        Raise(nameof(CardBrush));
        Raise(nameof(BadgeBrush));
        Raise(nameof(StatusBrush));
        Raise(nameof(StatusText));
    }

    /// <summary>RetroAchievements hash check, only when the user enabled it and saved credentials.</summary>
    public async Task CheckRetroAchievementsAsync()
    {
        if (!Prefs.GetBool(OnlinePrefs.RaEnabled)) return;
        var username = Prefs.GetString(OnlinePrefs.RaUsername) ?? string.Empty;
        var apiKey = Prefs.GetString(OnlinePrefs.RaApiKey) ?? string.Empty;
        if (username.Length == 0 || apiKey.Length == 0 || Rom.FilePath == null) return;

        RaBrush = (Brush)Application.Current.Resources["Text2"];
        RaText = Loc.Instance["raHashChecking"];

        var result = await OnlineServices.LookupRetroAchievementsAsync(Rom.FilePath, username, apiKey);
        if (result.Found)
        {
            RaBrush = DoneBrush;
            RaText = Loc.Instance.Format(
                "raHashFound", ("title", result.GameTitle ?? FileName), ("count", result.AchievementCount ?? 0));
        }
        else if (result.Error.Length == 0)
        {
            RaBrush = WarnBrush;
            RaText = Loc.Instance["raHashNotFound"];
        }
        else
        {
            RaText = string.Empty;
        }
    }

    public static string EstimateSize(long fileSizeBytes, string targetFormat, string compression)
    {
        double ratio;
        switch (targetFormat.ToUpperInvariant())
        {
            case "CHD": ratio = 0.60; break;
            case "CSO": ratio = compression == "Max" ? 0.60 : compression == "Fast" ? 0.80 : 0.70; break;
            case "RVZ": ratio = compression == "Max" ? 0.50 : 0.55; break;
            case "ECM": ratio = 0.95; break;
            case "ZIP": ratio = compression == "Max" ? 0.65 : 0.75; break;
            case "7Z": ratio = compression == "Max" ? 0.55 : 0.65; break;
            default: return string.Empty;
        }

        var estimated = Math.Round(fileSizeBytes * ratio);
        var inv = CultureInfo.InvariantCulture;
        if (estimated < 1024 * 1024) return $"~{(estimated / 1024).ToString("F0", inv)} KB";
        if (estimated < 1024 * 1024 * 1024) return $"~{(estimated / (1024 * 1024)).ToString("F1", inv)} MB";
        return $"~{(estimated / (1024.0 * 1024 * 1024)).ToString("F2", inv)} GB";
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
