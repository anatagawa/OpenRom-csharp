// OpenROM — Universal ROM Compression Suite
// C# port of the Dart core by M5 Dev | GPL v3

namespace OpenRom.Core.Internal;

internal static class PathUtil
{
    private static readonly char[] Separators = ['\\', '/'];

    /// <summary>Absolute, normalized path without trailing separator.</summary>
    public static string Canonical(string path)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full) ?? string.Empty;
        return full.Length > root.Length ? full.TrimEnd(Separators) : full;
    }

    public static bool PathsEqual(string a, string b) =>
        string.Equals(Canonical(a), Canonical(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>True when <paramref name="candidate"/> is <paramref name="basePath"/> or lives below it.</summary>
    public static bool IsWithin(string basePath, string candidate) =>
        string.Equals(candidate, basePath, StringComparison.OrdinalIgnoreCase) ||
        candidate.StartsWith(basePath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    public static string BaseName(string path) => Path.GetFileName(path.TrimEnd(Separators));

    public static string BaseNameWithoutExtension(string path) =>
        Path.GetFileNameWithoutExtension(path.TrimEnd(Separators));

    /// <summary>Directory containing <paramref name="path"/>, as an absolute path.</summary>
    public static string DirName(string path)
    {
        var full = Canonical(path);
        return Path.GetDirectoryName(full) ?? full;
    }

    /// <summary>Everything before the last '.', or the whole string when there is none.</summary>
    public static string StripLastExtension(string name)
    {
        var idx = name.LastIndexOf('.');
        return idx != -1 ? name[..idx] : name;
    }
}
