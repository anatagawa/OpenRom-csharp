// OpenROM — Universal ROM Compression Suite
// C# port of the Dart core by M5 Dev | GPL v3

using System.Text;
using System.Text.RegularExpressions;
using OpenRom.Core.Internal;

namespace OpenRom.Core;

public static partial class M3uGenerator
{
    [GeneratedRegex(@"\s*\((?:Disc|cd|disk)\s*\d+\)", RegexOptions.IgnoreCase)]
    private static partial Regex DiscTagRegex();

    /// <param name="outputPath">Either a target .m3u file or a directory (the name is then derived from the first disc).</param>
    public static string GenerateM3u(IReadOnlyList<string> discFiles, string outputPath, bool relative = true)
    {
        if (discFiles.Count == 0)
        {
            throw new ArgumentException("No disc files provided for M3U playlist.");
        }

        foreach (var f in discFiles)
        {
            if (!File.Exists(f))
            {
                throw new FileNotFoundException($"Disc file not found: {f}", f);
            }
        }

        var isM3uFile = outputPath.EndsWith(".m3u", StringComparison.OrdinalIgnoreCase);
        var targetDir = Directory.Exists(outputPath) || !isM3uFile
            ? outputPath
            : PathUtil.DirName(outputPath);

        Directory.CreateDirectory(targetDir);

        string m3uFilePath;
        if (isM3uFile)
        {
            m3uFilePath = outputPath;
        }
        else
        {
            var cleanName = DiscTagRegex().Replace(Path.GetFileName(discFiles[0]), string.Empty);
            m3uFilePath = Path.Combine(targetDir, $"{PathUtil.StripLastExtension(cleanName)}.m3u");
        }

        var m3uDir = PathUtil.DirName(m3uFilePath);
        var buffer = new StringBuilder();

        foreach (var discPath in discFiles)
        {
            var full = PathUtil.Canonical(discPath);
            buffer.Append(relative ? Path.GetRelativePath(m3uDir, full) : full).Append('\n');
        }

        File.WriteAllText(m3uFilePath, buffer.ToString());
        return m3uFilePath;
    }
}
