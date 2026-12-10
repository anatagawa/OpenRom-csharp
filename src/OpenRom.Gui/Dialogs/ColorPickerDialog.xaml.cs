// OpenROM — Universal ROM Compression Suite
// C# port of the Flutter GUI by M5 Dev | GPL v3

using System.Windows;
using System.Windows.Media;
using OpenRom.Gui.Services;

namespace OpenRom.Gui.Dialogs;

/// <summary>Simple HSV colour picker.</summary>
public partial class ColorPickerDialog : Window
{
    private bool _loading = true;
    private Color _color;

    private ColorPickerDialog(Color initial)
    {
        InitializeComponent();

        var (h, s, v) = ToHsv(initial);
        Hue.Value = h;
        Saturation.Value = s;
        Brightness.Value = v;
        _loading = false;
        _color = initial;
        Refresh();
    }

    /// <returns>The picked colour, or null when cancelled.</returns>
    public static Color? Pick(Color initial)
    {
        var dialog = new ColorPickerDialog(initial) { Owner = Application.Current.MainWindow };
        return dialog.ShowDialog() == true ? dialog._color : null;
    }

    private void OnChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        _color = FromHsv(Hue.Value, Saturation.Value, Brightness.Value);
        Refresh();
    }

    private void Refresh()
    {
        var brush = new SolidColorBrush(_color);
        Preview.Background = brush;
        Hue.Foreground = Saturation.Foreground = Brightness.Foreground = brush;
        HexText.Text = ThemeConfig.ToHex(_color).ToUpperInvariant();
    }

    private void OnApply(object sender, RoutedEventArgs e) => DialogResult = true;

    public static (double H, double S, double V) ToHsv(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var delta = max - min;

        double h = 0;
        if (delta > 0)
        {
            if (max == r) h = 60 * (((g - b) / delta) % 6);
            else if (max == g) h = 60 * ((b - r) / delta + 2);
            else h = 60 * ((r - g) / delta + 4);
        }
        if (h < 0) h += 360;

        return (h, max == 0 ? 0 : delta / max, max);
    }

    public static Color FromHsv(double h, double s, double v)
    {
        var c = v * s;
        var x = c * (1 - Math.Abs(h / 60 % 2 - 1));
        var m = v - c;

        var (r, g, b) = ((int)(h / 60) % 6) switch
        {
            0 => (c, x, 0.0),
            1 => (x, c, 0.0),
            2 => (0.0, c, x),
            3 => (0.0, x, c),
            4 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };

        static byte Channel(double value) => (byte)Math.Round(Math.Clamp(value, 0, 1) * 255);
        return Color.FromRgb(Channel(r + m), Channel(g + m), Channel(b + m));
    }
}
