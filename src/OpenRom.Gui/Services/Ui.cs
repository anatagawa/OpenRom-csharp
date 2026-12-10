// OpenROM — Universal ROM Compression Suite
// C# port of the Flutter GUI by M5 Dev | GPL v3

using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;

namespace OpenRom.Gui.Services;

/// <summary>true -> Visible, false -> Collapsed; pass "invert" as parameter for the opposite.</summary>
public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var visible = value is true;
        if (parameter as string == "invert") visible = !visible;
        return visible ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public static class Ui
{
    /// <summary>Clips an element to a rounded rectangle that follows the theme's corner radius.</summary>
    public static readonly DependencyProperty RoundClipProperty = DependencyProperty.RegisterAttached(
        "RoundClip", typeof(bool), typeof(Ui), new PropertyMetadata(false, OnRoundClipChanged));

    public static void SetRoundClip(DependencyObject element, bool value) => element.SetValue(RoundClipProperty, value);

    public static bool GetRoundClip(DependencyObject element) => (bool)element.GetValue(RoundClipProperty);

    private static void OnRoundClipChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element || e.NewValue is not true) return;

        void Update()
        {
            var radius = Math.Max(0, ThemeService.Instance.Current.BorderRadius - 1.5);
            element.Clip = new RectangleGeometry(new Rect(0, 0, element.ActualWidth, element.ActualHeight), radius, radius);
        }

        element.SizeChanged += (_, _) => Update();
        element.Loaded += (_, _) => Update();
    }

    public static Brush Brush(string key) => (Brush)Application.Current.Resources[key];

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    /// <summary>Colours the native title bar like the theme (Windows 11; dark caption on Windows 10).</summary>
    public static void ApplyTitleBarTheme(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        var theme = ThemeService.Instance.Current;
        static int ColorRef(Color c) => c.R | (c.G << 8) | (c.B << 16);

        try
        {
            var dark = 1;
            DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
            var caption = ColorRef(theme.SidebarBg);
            DwmSetWindowAttribute(hwnd, 35, ref caption, sizeof(int)); // DWMWA_CAPTION_COLOR
            var text = ColorRef(theme.TextPrimary);
            DwmSetWindowAttribute(hwnd, 36, ref text, sizeof(int)); // DWMWA_TEXT_COLOR
        }
        catch
        {
            // Older Windows: keep the default title bar
        }
    }

    public static void OpenUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != "https" && uri.Scheme != "http")) return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch
        {
            // No browser available
        }
    }
}
