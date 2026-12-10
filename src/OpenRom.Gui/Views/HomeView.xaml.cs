// OpenROM — Universal ROM Compression Suite
// C# port of the Flutter GUI by M5 Dev | GPL v3

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OpenRom.Gui.Dialogs;
using OpenRom.Gui.Models;
using OpenRom.Gui.Services;
using OpenRom.Gui.ViewModels;

namespace OpenRom.Gui.Views;

/// <summary>Conversion queue: ROM cards, drop zone and execution log.</summary>
public partial class HomeView : UserControl
{
    private const string JobDragFormat = "OpenRom.JobItem";
    private const int MaxLogChars = 400_000;

    private Point _dragStart;

    public HomeView()
    {
        InitializeComponent();
        UpdateEmptyHint();
        Loc.Instance.PropertyChanged += (_, _) => UpdateEmptyHint();

        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is HomeViewModel old) old.LogAdded -= OnLogAdded;
            if (e.NewValue is HomeViewModel vm) vm.LogAdded += OnLogAdded;
        };
    }

    private HomeViewModel? ViewModel => DataContext as HomeViewModel;

    private void UpdateEmptyHint() =>
        EmptyHint.Text = $"{Loc.Instance["dropZoneHint"]}, {Loc.Instance["dropZoneSubHint"].ToLower()}";

    private void OnLogAdded(string? line)
    {
        if (line == null)
        {
            LogBox.Clear();
        }
        else
        {
            AppendLog(line);
        }
    }

    public void AppendLog(string line)
    {
        if (LogBox.Text.Length > MaxLogChars)
        {
            LogBox.Text = LogBox.Text[(MaxLogChars / 4)..];
        }
        LogBox.AppendText(line + Environment.NewLine);
        LogBox.ScrollToEnd();
    }

    // ---- File drop ----

    private static bool HasFiles(DragEventArgs e) => e.Data.GetDataPresent(DataFormats.FileDrop);

    private void OnDragEnter(object sender, DragEventArgs e)
    {
        if (HasFiles(e)) DropOverlay.Visibility = Visibility.Visible;
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = HasFiles(e) ? DragDropEffects.Copy
            : e.Data.GetDataPresent(JobDragFormat) ? DragDropEffects.Move
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDragLeave(object sender, DragEventArgs e) => DropOverlay.Visibility = Visibility.Collapsed;

    private void OnDrop(object sender, DragEventArgs e)
    {
        DropOverlay.Visibility = Visibility.Collapsed;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } paths)
        {
            ViewModel?.AddFilesFromPaths(paths);
        }
    }

    // ---- Cards ----

    private static JobItem? JobOf(object sender) => (sender as FrameworkElement)?.DataContext as JobItem;

    private void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        if (JobOf(sender) is { } job) ViewModel?.RemoveJob(job);
    }

    private void OnCardClick(object sender, MouseButtonEventArgs e)
    {
        if (JobOf(sender) is not { IsFailed: true } job) return;

        var details = !string.IsNullOrEmpty(job.ErrorMessage) ? job.ErrorMessage : string.Join('\n', job.Logs);
        AppDialog.ShowError(job.Error ?? OpenRomError.ConversionFailed, details);
    }

    // Drag a card onto another one to reorder the queue
    private void OnCardMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            _dragStart = e.GetPosition(this);
            return;
        }
        if (JobOf(sender) is not { } job || e.OriginalSource is Button) return;

        var delta = e.GetPosition(this) - _dragStart;
        if (Math.Abs(delta.Y) > SystemParameters.MinimumVerticalDragDistance * 2)
        {
            DragDrop.DoDragDrop((DependencyObject)sender, new DataObject(JobDragFormat, job), DragDropEffects.Move);
        }
    }

    private void OnCardDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(JobDragFormat) is JobItem dragged && JobOf(sender) is { } target)
        {
            ViewModel?.MoveJob(dragged, target);
            e.Handled = true;
        }
    }

    private void OnClearCompletedClick(object sender, RoutedEventArgs e) => ViewModel?.ClearCompleted();

    private void OnClearLogsClick(object sender, RoutedEventArgs e) => ViewModel?.ClearLogs();

    private void OnCloseTerminalClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel is { } vm) vm.ShowTerminal = false;
    }
}
