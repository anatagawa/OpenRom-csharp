// OpenROM — Universal ROM Compression Suite
// C# port of the Flutter GUI by M5 Dev | GPL v3

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OpenRom.Gui.Models;
using OpenRom.Gui.Services;

namespace OpenRom.Gui.Dialogs;

public sealed record DialogButton(string Id, string Label, bool Primary = false, Color? Color = null);

/// <summary>Themed modal dialog: message, optional collapsible details, custom buttons.</summary>
public partial class AppDialog : Window
{
    private string? _result;

    private AppDialog()
    {
        InitializeComponent();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
        };
    }

    /// <returns>The id of the clicked button, or null when dismissed.</returns>
    public static string? Show(
        string title,
        string message,
        string? subText = null,
        string? details = null,
        string? icon = null,
        Color? iconColor = null,
        IReadOnlyList<DialogButton>? buttons = null)
    {
        var dialog = new AppDialog();
        var owner = Application.Current.MainWindow;
        if (owner is { IsLoaded: true })
        {
            dialog.Owner = owner;
            dialog.FlowDirection = owner.FlowDirection;
        }
        else
        {
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        dialog.TitleText.Text = title;
        dialog.MessageText.Text = message;

        if (icon != null)
        {
            dialog.IconText.Text = icon;
            dialog.IconText.Foreground = new SolidColorBrush(iconColor ?? ThemeService.Instance.Current.Accent);
            dialog.IconText.Visibility = Visibility.Visible;
        }
        if (!string.IsNullOrWhiteSpace(subText))
        {
            dialog.SubText.Text = subText;
            dialog.SubText.Visibility = Visibility.Visible;
        }
        if (!string.IsNullOrWhiteSpace(details))
        {
            dialog.DetailsText.Text = details.Trim();
            dialog.DetailsPanel.Visibility = Visibility.Visible;
        }

        foreach (var spec in buttons ?? [new DialogButton("close", Loc.Instance["closeButton"], Primary: true)])
        {
            var button = new Button
            {
                Content = spec.Label,
                Margin = new Thickness(8, 0, 0, 0),
                MinWidth = 84,
                Style = (Style)dialog.FindResource(spec.Primary ? "AccentButton" : "TextButton"),
                IsDefault = spec.Primary,
            };
            if (spec is { Primary: true, Color: not null })
            {
                button.Background = new SolidColorBrush(spec.Color.Value);
            }
            button.Click += (_, _) =>
            {
                dialog._result = spec.Id;
                dialog.Close();
            };
            dialog.Buttons.Children.Add(button);
        }

        dialog.ShowDialog();
        return dialog._result;
    }

    /// <summary>The error dialog of the original: icon, explanation, suggested action, details.</summary>
    /// <returns>True when the user chose the suggested action.</returns>
    public static bool ShowError(OpenRomError error, string? details = null)
    {
        var result = Show(
            error.Title(),
            error.Message(),
            subText: error.Action(),
            details: details,
            icon: error.Icon(),
            iconColor: error.Color(),
            buttons:
            [
                new DialogButton("close", Loc.Instance["closeButton"]),
                new DialogButton("action", error.ActionLabel(), Primary: true, Color: error.Color()),
            ]);
        return result == "action";
    }

    private void OnToggleDetails(object sender, RoutedEventArgs e)
    {
        var expand = DetailsBox.Visibility != Visibility.Visible;
        DetailsBox.Visibility = expand ? Visibility.Visible : Visibility.Collapsed;
        DetailsArrow.Text = expand ? "" : "";
    }

    private void OnDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is not TextBox)
        {
            try
            {
                DragMove();
            }
            catch (InvalidOperationException)
            {
                // Button released before the drag started
            }
        }
    }
}
