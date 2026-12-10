// OpenROM — Universal ROM Compression Suite
// C# port of the Flutter GUI by M5 Dev | GPL v3

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OpenRom.Gui.Dialogs;
using OpenRom.Gui.Services;

namespace OpenRom.Gui.Views;

/// <summary>Builds a custom theme from the current one, with a live preview.</summary>
public partial class ThemeEditorView : UserControl
{
    private ThemeConfig _edited = ThemeService.Instance.Current;

    public ThemeEditorView()
    {
        InitializeComponent();
        NameBox.Text = _edited.Name;
        Rebuild();
    }

    private static SolidColorBrush B(Color color) => new(color);

    private void Rebuild()
    {
        ColorRows.Children.Clear();
        AddRow("Background", _edited.Background, c => _edited with { Background = c });
        AddRow("Surface", _edited.Surface, c => _edited with { Surface = c });
        AddRow("Accent", _edited.Accent, c => _edited with { Accent = c });
        AddRow("Text Primary", _edited.TextPrimary, c => _edited with { TextPrimary = c });
        AddRow("Text Secondary", _edited.TextSecondary, c => _edited with { TextSecondary = c });
        AddRow("Sidebar Background", _edited.SidebarBg, c => _edited with { SidebarBg = c });
        AddRow("Card Background", _edited.CardBg, c => _edited with { CardBg = c });
        AddRow("Terminal Background", _edited.TerminalBg, c => _edited with { TerminalBg = c });
        AddRow("Terminal Text", _edited.TerminalText, c => _edited with { TerminalText = c });

        var t = _edited;
        PreviewFrame.Background = B(t.Background);
        PreviewFrame.CornerRadius = new CornerRadius(t.BorderRadius);
        PreviewFrame.BorderBrush = B(Color.FromArgb(0x66, t.Accent.R, t.Accent.G, t.Accent.B));
        PreviewSidebar.Background = B(t.SidebarBg);
        PreviewSidebar.CornerRadius = new CornerRadius(t.BorderRadius, 0, 0, t.BorderRadius);
        PreviewLogo.Fill = PreviewNav1.Foreground = B(t.Accent);
        PreviewNav2.Foreground = PreviewNav3.Foreground = B(t.TextSecondary);
        PreviewCard.Background = B(t.CardBg);
        PreviewTitle.Foreground = B(t.TextPrimary);
        PreviewSub.Foreground = B(t.TextSecondary);
        PreviewTerminal.Background = B(t.TerminalBg);
        PreviewLog.Foreground = B(t.TerminalText);
        PreviewButton.Background = B(t.Accent);
        PreviewButton.CornerRadius = new CornerRadius(t.BorderRadius / 2);
    }

    // One colour row: label + swatch button + hex value
    private void AddRow(string label, Color current, Func<Color, ThemeConfig> apply)
    {
        var swatch = new Border
        {
            Width = 36,
            Height = 36,
            CornerRadius = new CornerRadius(8),
            Background = B(current),
            BorderBrush = B(Color.FromArgb(0x3D, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
        };
        swatch.MouseLeftButtonUp += (_, _) =>
        {
            if (ColorPickerDialog.Pick(current) is { } picked)
            {
                _edited = apply(picked);
                Rebuild();
            }
        };

        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 6) };
        row.Children.Add(new TextBlock { Text = label, Width = 160, FontSize = 14, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(swatch);
        row.Children.Add(new TextBlock
        {
            Text = ThemeConfig.ToHex(current).ToUpperInvariant(),
            Margin = new Thickness(12, 0, 0, 0),
            FontFamily = (FontFamily)FindResource("MonoFont"),
            FontSize = 12,
            Foreground = Ui.Brush("Text2"),
            VerticalAlignment = VerticalAlignment.Center,
        });
        ColorRows.Children.Add(row);
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        var name = NameBox.Text.Trim();
        var saved = _edited with { Name = name.Length == 0 ? "Custom Theme" : name };

        try
        {
            ThemeService.Instance.SaveCustomTheme(saved);
            ThemeService.Instance.SetTheme(saved);
            _edited = saved;
            MainWindow.ShowSnackbar($"Theme \"{saved.Name}\" saved!");
        }
        catch (Exception ex)
        {
            MainWindow.ShowSnackbar($"Failed to save custom theme: {ex.Message}");
        }
    }
}
