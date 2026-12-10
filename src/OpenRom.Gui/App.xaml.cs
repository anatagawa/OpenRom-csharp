// OpenROM — Universal ROM Compression Suite
// C# port of the Flutter GUI by M5 Dev | GPL v3

using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OpenRom.Core;
using OpenRom.Gui.Dialogs;
using OpenRom.Gui.Models;
using OpenRom.Gui.Services;

namespace OpenRom.Gui;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        Logger.EchoToConsole = false;
        Loc.Instance.Init();
        ThemeService.Instance.Init();

        DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true;
            AppDialog.ShowError(OpenRomError.UnknownError, args.Exception.ToString());
        };

        var window = new MainWindow();
        MainWindow = window;

        // Developer aid: "--screenshot <file.png> [--page <0-6>] [--demo] [--add <path>]... [--convert]"
        // renders the window (after converting the added files, if asked) and exits
        var shot = Array.IndexOf(e.Args, "--screenshot");
        if (shot >= 0 && shot + 1 < e.Args.Length)
        {
            RunScreenshotMode(window, e.Args, e.Args[shot + 1]);
            return;
        }

        window.Show();
    }

    private async void RunScreenshotMode(MainWindow window, string[] args, string path)
    {
        var page = Array.IndexOf(args, "--page");
        if (page >= 0 && page + 1 < args.Length && int.TryParse(args[page + 1], out var index))
        {
            window.Navigate(index);
        }
        if (args.Contains("--demo")) window.LoadDemoContent();

        window.Show();

        var files = args.Where((_, i) => i > 0 && args[i - 1] == "--add").ToList();
        await window.AddAndConvertAsync(files, convert: args.Contains("--convert"));

        await Task.Delay(900);
        SaveScreenshot(window, path);
        Shutdown();
    }

    private static void SaveScreenshot(Window window, string path)
    {
        var root = (FrameworkElement)window.Content;
        var dpi = VisualTreeHelper.GetDpi(root);
        var bitmap = new RenderTargetBitmap(
            (int)(root.ActualWidth * dpi.DpiScaleX),
            (int)(root.ActualHeight * dpi.DpiScaleY),
            dpi.PixelsPerInchX,
            dpi.PixelsPerInchY,
            PixelFormats.Pbgra32);

        // The window background is not part of the content element
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawRectangle(window.Background, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            context.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
        }
        bitmap.Render(visual);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
