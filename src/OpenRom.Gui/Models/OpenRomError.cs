// OpenROM — Universal ROM Compression Suite
// C# port of the Flutter GUI by M5 Dev | GPL v3

using System.Windows.Media;
using OpenRom.Gui.Services;

namespace OpenRom.Gui.Models;

public enum OpenRomError
{
    UnsupportedFormat, // file format not in the conversion map
    DiskSpaceLow, // not enough space for output
    ToolFailed, // chdman/maxcso/etc crashed or is missing
    ConversionFailed, // conversion exited with non-zero code
    FileNotFound, // input file missing or moved
    OutputDirNotFound, // output directory doesn't exist
    PermissionDenied, // can't write to output directory
    CorruptedFile, // file is unreadable or 0 bytes
    UnknownError, // fallback for anything else
}

public sealed class OpenRomException(OpenRomError error, string? details = null) : Exception(details ?? error.Title())
{
    public OpenRomError Error { get; } = error;
    public string? Details { get; } = details;
}

public static class OpenRomErrorExtensions
{
    public static string Title(this OpenRomError error) => error switch
    {
        OpenRomError.UnsupportedFormat => "Unsupported Format",
        OpenRomError.DiskSpaceLow => "Low Disk Space",
        OpenRomError.ToolFailed => "Tool Crashed",
        OpenRomError.ConversionFailed => "Conversion Failed",
        OpenRomError.FileNotFound => "File Not Found",
        OpenRomError.OutputDirNotFound => "Output Folder Missing",
        OpenRomError.PermissionDenied => "Permission Denied",
        OpenRomError.CorruptedFile => "Corrupted File",
        _ => "Unexpected Error",
    };

    public static string Message(this OpenRomError error) => Loc.Instance[error switch
    {
        OpenRomError.UnsupportedFormat => "errorUnsupportedFormat",
        OpenRomError.DiskSpaceLow => "errorDiskSpace",
        OpenRomError.ToolFailed => "errorToolFailed",
        OpenRomError.ConversionFailed => "errorConversionFailed",
        OpenRomError.FileNotFound => "errorFileNotFound",
        OpenRomError.OutputDirNotFound => "errorOutputDirNotFound",
        OpenRomError.PermissionDenied => "errorPermissionDenied",
        OpenRomError.CorruptedFile => "errorCorruptedFile",
        _ => "errorUnknown",
    }];

    public static string Action(this OpenRomError error) => error switch
    {
        OpenRomError.UnsupportedFormat => "Check the conversion matrix in the docs.",
        OpenRomError.DiskSpaceLow => "Free up disk space and try again.",
        OpenRomError.ToolFailed => "The ROM file might be corrupted or unsupported.",
        OpenRomError.ConversionFailed => "Check the terminal log for details.",
        OpenRomError.FileNotFound => "Re-add the file to the queue.",
        OpenRomError.OutputDirNotFound => "Choose a different output folder in Settings.",
        OpenRomError.PermissionDenied => "Choose a folder you have write access to.",
        OpenRomError.CorruptedFile => "Try re-downloading or re-ripping the ROM.",
        _ => "Please report this on GitHub with the terminal log.",
    };

    public static string ActionLabel(this OpenRomError error) => error switch
    {
        OpenRomError.UnsupportedFormat => "Open Docs",
        OpenRomError.DiskSpaceLow => Loc.Instance["retryButton"],
        OpenRomError.ToolFailed or OpenRomError.UnknownError => Loc.Instance["reportBugButton"],
        OpenRomError.ConversionFailed => "View Log",
        OpenRomError.FileNotFound or OpenRomError.CorruptedFile => Loc.Instance["closeButton"],
        _ => "Open Settings",
    };

    /// <summary>Segoe Fluent / MDL2 glyph.</summary>
    public static string Icon(this OpenRomError error) => error switch
    {
        OpenRomError.UnsupportedFormat => "",
        OpenRomError.DiskSpaceLow => "",
        OpenRomError.ToolFailed => "",
        OpenRomError.ConversionFailed => "",
        OpenRomError.FileNotFound => "",
        OpenRomError.OutputDirNotFound => "",
        OpenRomError.PermissionDenied => "",
        OpenRomError.CorruptedFile => "",
        _ => "",
    };

    public static Color Color(this OpenRomError error) => error switch
    {
        OpenRomError.UnsupportedFormat or OpenRomError.DiskSpaceLow or
        OpenRomError.FileNotFound or OpenRomError.OutputDirNotFound => Colors.Orange,
        _ => System.Windows.Media.Color.FromRgb(0xF4, 0x43, 0x36),
    };
}
