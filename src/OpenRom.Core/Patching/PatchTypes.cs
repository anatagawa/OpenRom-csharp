// OpenROM — Universal ROM Compression Suite
// C# port of the Dart patcher library by M5 Dev | GPL v3

using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace OpenRom.Core.Patching;

/// <summary>A patch that cannot be applied or built; the message is meant for the user.</summary>
public sealed class PatchException(string message) : Exception(message);

public enum CheckOutcome
{
    Passed,
    Skipped,
}

/// <summary>One verification a patch format carries (checksum, size...), and whether it was enforced.</summary>
public sealed record PatchCheck(string Label, CheckOutcome Outcome);

public sealed record PatchReport(string Format, IReadOnlyList<PatchCheck> Checks)
{
    public PatchReport(string format) : this(format, []) { }
}

public sealed record PatchBuildReport(string Format, long OutputSizeBytes, string OutputPath, string? ManifestPath);

public static class Checksums
{
    private static readonly ushort[] Crc16Table = BuildCrc16Table();

    private static ushort[] BuildCrc16Table()
    {
        var table = new ushort[256];
        for (var i = 0; i < 256; i++)
        {
            var crc = (ushort)(i << 8);
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (ushort)((crc & 0x8000) != 0 ? (crc << 1) ^ 0x1021 : crc << 1);
            }
            table[i] = crc;
        }
        return table;
    }

    public static uint Crc32(ReadOnlySpan<byte> bytes) => RomRenamer.GetCrc32(bytes);

    /// <summary>CRC-16/CCITT-FALSE (polynomial 0x1021, initial value 0xFFFF), as used by GBA APS patches.</summary>
    public static ushort Crc16(ReadOnlySpan<byte> data)
    {
        ushort crc = 0xFFFF;
        foreach (var b in data)
        {
            crc = (ushort)((crc << 8) ^ Crc16Table[((crc >> 8) ^ b) & 0xFF]);
        }
        return crc;
    }
}

public sealed record RomIdentity(string FileName, long SizeBytes, string Crc32, string Sha256)
{
    public static RomIdentity FromFile(string path)
    {
        var bytes = File.ReadAllBytes(path);
        return new RomIdentity(
            Path.GetFileName(path),
            bytes.Length,
            Checksums.Crc32(bytes).ToString("x8", CultureInfo.InvariantCulture),
            Convert.ToHexStringLower(SHA256.HashData(bytes)));
    }

    internal Dictionary<string, object> ToJson() => new()
    {
        ["fileName"] = FileName,
        ["sizeBytes"] = SizeBytes,
        ["crc32"] = Crc32,
        ["sha256"] = Sha256,
    };

    internal static RomIdentity FromJson(JsonElement json) => new(
        json.TryGetProperty("fileName", out var name) && name.ValueKind == JsonValueKind.String ? name.GetString()! : string.Empty,
        json.GetProperty("sizeBytes").GetInt64(),
        json.GetProperty("crc32").GetString()!,
        json.GetProperty("sha256").GetString()!);
}

/// <summary>
/// "&lt;patch&gt;.json" sidecar written next to patches built by OpenROM: it pins the exact base ROM
/// (size + SHA-256) so formats without checksums cannot be applied to the wrong file.
/// </summary>
public sealed record PatchManifest(string Format, RomIdentity BaseRom, RomIdentity TargetRom)
{
    public const int SchemaVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static string SidecarPath(string patchPath) => $"{patchPath}.json";

    /// <returns>Null when the patch has no manifest.</returns>
    public static PatchManifest? ReadForPatch(string patchPath)
    {
        var sidecar = SidecarPath(patchPath);
        if (!File.Exists(sidecar)) return null;

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(sidecar));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new FormatException("Manifest root must be an object.");
            }
            if (!root.TryGetProperty("schemaVersion", out var version) ||
                !version.TryGetInt32(out var v) || v != SchemaVersion)
            {
                throw new PatchException("Unsupported patch manifest schema.");
            }
            return new PatchManifest(
                root.TryGetProperty("format", out var format) && format.ValueKind == JsonValueKind.String
                    ? format.GetString()!
                    : "unknown",
                RomIdentity.FromJson(root.GetProperty("baseRom")),
                RomIdentity.FromJson(root.GetProperty("targetRom")));
        }
        catch (PatchException)
        {
            throw;
        }
        catch (Exception e)
        {
            throw new PatchException($"Invalid patch manifest: {e.Message}");
        }
    }

    public void WriteForPatch(string patchPath)
    {
        var json = new Dictionary<string, object>
        {
            ["schemaVersion"] = SchemaVersion,
            ["format"] = Format,
            ["baseRom"] = BaseRom.ToJson(),
            ["targetRom"] = TargetRom.ToJson(),
        };
        File.WriteAllText(SidecarPath(patchPath), JsonSerializer.Serialize(json, JsonOptions) + "\n");
    }

    public void ValidateBase(string romPath)
    {
        if (!File.Exists(romPath))
        {
            throw new PatchException($"Base ROM not found: {romPath}");
        }

        var actual = RomIdentity.FromFile(romPath);
        if (actual.SizeBytes != BaseRom.SizeBytes ||
            !string.Equals(actual.Sha256, BaseRom.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new PatchException(
                $"Base ROM mismatch. Expected {BaseRom.FileName} " +
                $"(size {BaseRom.SizeBytes}, SHA-256 {BaseRom.Sha256}), " +
                $"but received {actual.FileName} " +
                $"(size {actual.SizeBytes}, SHA-256 {actual.Sha256}).");
        }
    }
}
