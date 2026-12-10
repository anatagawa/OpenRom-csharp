// OpenROM — Universal ROM Compression Suite
// C# port of the Dart core by M5 Dev | GPL v3

using OpenRom.Core.Internal;

namespace OpenRom.Core;

/// <param name="System">NES | SNES | GB/GBC | GBA</param>
/// <param name="Confidence">certain | likely | unlikely</param>
public sealed record HeaderInfo(string System, int HeaderSize, bool HasHeader, string Confidence);

public static class HeaderRemover
{
    /// <summary>System -> ROM extensions it is recognised by.</summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> SupportedHeaders =
        new Dictionary<string, IReadOnlyList<string>>
        {
            ["NES"] = [".nes"],
            ["SNES"] = [".smc", ".sfc", ".fig", ".swc"],
            ["GB/GBC"] = [".gb", ".gbc"],
            ["GBA"] = [".gba"],
        };

    private static ReadOnlySpan<byte> NesMagic => [0x4E, 0x45, 0x53, 0x1A];

    private static bool VerifySnesInternalHeader(ReadOnlySpan<byte> data, int offset)
    {
        if (data.Length < offset + 0x40) return false;

        var complement = data[offset + 0x1C] | (data[offset + 0x1D] << 8);
        var checksum = data[offset + 0x1E] | (data[offset + 0x1F] << 8);
        return (checksum ^ complement) == 0xFFFF && complement != 0;
    }

    private static byte[] ReadPrefix(string filepath, int size)
    {
        using var fs = File.OpenRead(filepath);
        var buffer = new byte[(int)Math.Min(size, fs.Length)];
        var read = fs.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        return read == buffer.Length ? buffer : buffer[..read];
    }

    public static HeaderInfo? DetectHeader(string filepath)
    {
        if (!File.Exists(filepath)) return null;

        var ext = Path.GetExtension(filepath).ToLowerInvariant();
        var system = SupportedHeaders.FirstOrDefault(kv => kv.Value.Contains(ext)).Key;
        if (system == null) return null;

        var fileSize = new FileInfo(filepath).Length;
        var rem = fileSize % 1024;

        switch (system)
        {
            case "NES":
                try
                {
                    return ReadPrefix(filepath, 4).AsSpan().SequenceEqual(NesMagic)
                        ? new HeaderInfo("NES", 16, true, "certain")
                        : new HeaderInfo("NES", 0, false, "certain");
                }
                catch
                {
                    return null;
                }

            case "SNES":
                try
                {
                    ReadOnlySpan<byte> headerData = ReadPrefix(filepath, 0x10200);

                    if (VerifySnesInternalHeader(headerData, 0x81C0) ||
                        VerifySnesInternalHeader(headerData, 0x101C0))
                    {
                        return new HeaderInfo("SNES", 512, true, "certain");
                    }
                    if (VerifySnesInternalHeader(headerData, 0x7FC0) ||
                        VerifySnesInternalHeader(headerData, 0xFFC0))
                    {
                        return new HeaderInfo("SNES", 0, false, "certain");
                    }
                }
                catch
                {
                    // Fall back to the size heuristic
                }

                if (rem == 512) return new HeaderInfo("SNES", 512, true, "likely");
                if (rem == 0) return new HeaderInfo("SNES", 0, false, "certain");
                return new HeaderInfo("SNES", 0, false, "unlikely");

            case "GB/GBC":
                if (rem == 512) return new HeaderInfo("GB/GBC", 512, true, "certain");
                if (rem == 0) return new HeaderInfo("GB/GBC", 0, false, "certain");
                return new HeaderInfo("GB/GBC", 0, false, "likely");

            case "GBA":
                return new HeaderInfo("GBA", 0, false, "certain");
        }

        return null;
    }

    public static string RemoveHeader(string filepath, string? outputDir = null, bool backup = true)
    {
        if (!File.Exists(filepath))
        {
            throw new FileNotFoundException($"ROM file not found: {filepath}", filepath);
        }

        var info = DetectHeader(filepath);
        var targetDir = !string.IsNullOrEmpty(outputDir) ? outputDir : PathUtil.DirName(filepath);
        Directory.CreateDirectory(targetDir);

        var cleanPath = Path.Combine(targetDir, Path.GetFileName(filepath));
        var inPlace = PathUtil.PathsEqual(cleanPath, filepath);

        if (backup && inPlace)
        {
            var bakPath = $"{filepath}.bak";
            if (!File.Exists(bakPath))
            {
                File.Copy(filepath, bakPath);
            }
        }

        if (info is not { HasHeader: true, HeaderSize: > 0 })
        {
            if (!inPlace)
            {
                File.Copy(filepath, cleanPath, overwrite: true);
            }
            return cleanPath;
        }

        // The Dart original opens the destination for writing while still reading the
        // source, which truncates the ROM when both are the same file. Going through a
        // temporary file keeps the in-place case correct.
        var writePath = inPlace ? $"{cleanPath}.openrom-tmp" : cleanPath;
        using (var input = File.OpenRead(filepath))
        using (var output = File.Create(writePath))
        {
            input.Position = info.HeaderSize;
            input.CopyTo(output, 1024 * 1024);
        }
        if (inPlace)
        {
            File.Move(writePath, cleanPath, overwrite: true);
        }

        return cleanPath;
    }
}
