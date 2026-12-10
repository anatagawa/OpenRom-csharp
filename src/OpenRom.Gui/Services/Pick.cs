// OpenROM — Universal ROM Compression Suite
// C# port of the Flutter GUI by M5 Dev | GPL v3

using System.Windows;
using Microsoft.Win32;

namespace OpenRom.Gui.Services;

/// <summary>File and folder pickers.</summary>
public static class Pick
{
    private static Window? Owner => Application.Current.MainWindow;

    /// <param name="extensions">Without dots, e.g. "bin", "cue". Empty = any file.</param>
    private static string Filter(string[] extensions) =>
        extensions.Length == 0
            ? "All files|*.*"
            : $"{string.Join(", ", extensions.Select(e => $"*.{e}"))}|{string.Join(';', extensions.Select(e => $"*.{e}"))}|All files|*.*";

    public static string? File(params string[] extensions)
    {
        var dialog = new OpenFileDialog { Filter = Filter(extensions), CheckFileExists = true };
        return dialog.ShowDialog(Owner) == true ? dialog.FileName : null;
    }

    public static string[] Files(params string[] extensions)
    {
        var dialog = new OpenFileDialog { Filter = Filter(extensions), CheckFileExists = true, Multiselect = true };
        return dialog.ShowDialog(Owner) == true ? dialog.FileNames : [];
    }

    public static string? Folder()
    {
        var dialog = new OpenFolderDialog();
        return dialog.ShowDialog(Owner) == true ? dialog.FolderName : null;
    }

    public static string? Save(string suggestedName, params string[] extensions)
    {
        var dialog = new SaveFileDialog { Filter = Filter(extensions), FileName = suggestedName, OverwritePrompt = true };
        return dialog.ShowDialog(Owner) == true ? dialog.FileName : null;
    }

    /// <summary>Paths carried by a file drop, or an empty array.</summary>
    public static string[] Dropped(DragEventArgs e) => e.Data.GetData(DataFormats.FileDrop) as string[] ?? [];
}
