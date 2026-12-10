// OpenROM — Universal ROM Compression Suite
// C# port of the Dart core by M5 Dev | GPL v3

using System.Globalization;
using System.Text;

namespace OpenRom.Core;

public sealed record IpBinField(int Offset, int Length, string Name);

/// <summary>Decoded Dreamcast IP.BIN (boot sector metadata).</summary>
public sealed class IpBinData
{
    /// <summary>The untouched first 2048 bytes; edited fields are patched on top of it.</summary>
    public required byte[] Raw { get; init; }
    public required string Path { get; init; }

    /// <summary>Field name -> text, in on-disc order. See <see cref="IpBinEditor.Fields"/>.</summary>
    public OrderedDictionary<string, string> Fields { get; } = [];

    /// <summary>
    /// "Japan" / "USA" / "Europe". When not null it replaces the region_code field on write.
    /// </summary>
    public List<string>? Regions { get; set; }

    public string this[string name]
    {
        get => Fields.TryGetValue(name, out var value) ? value : string.Empty;
        set => Fields[name] = value;
    }

    public Dictionary<string, object?> ToJson()
    {
        var json = new Dictionary<string, object?>();
        foreach (var (key, value) in Fields) json[key] = value;
        json["regions"] = Regions ?? [];
        return json;
    }
}

public static class IpBinEditor
{
    public const int IpBinSize = 2048;

    public static readonly IReadOnlyList<IpBinField> Fields =
    [
        new(0x00, 16, "hardware_id"),
        new(0x10, 16, "maker_id"),
        new(0x20, 10, "product_number"),
        new(0x2A, 6, "product_version"),
        new(0x30, 8, "release_date"),
        new(0x38, 8, "boot_filename"),
        new(0x40, 16, "software_type"),
        new(0x50, 8, "region_code"),
        new(0x58, 8, "peripherals"),
        new(0x60, 16, "product_name"),
        new(0x70, 16, "product_name_2"),
    ];

    /// <summary>Region letter -> name, in the order letters are written back.</summary>
    public static readonly IReadOnlyList<KeyValuePair<string, string>> RegionFlags =
    [
        new("J", "Japan"),
        new("U", "USA"),
        new("E", "Europe"),
    ];

    private static string DecodeAscii(ReadOnlySpan<byte> raw)
    {
        var sb = new StringBuilder(raw.Length);
        foreach (var b in raw) sb.Append(b < 0x80 ? (char)b : '�');
        return sb.ToString();
    }

    public static IpBinData Read(string path)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"IP.BIN not found: {path}", path);
        }
        return Parse(File.ReadAllBytes(path), path);
    }

    /// <summary>Decodes an IP.BIN already in memory (for instance one extracted from a GDI).</summary>
    public static IpBinData Parse(byte[] data, string path = "")
    {
        if (data.Length < IpBinSize)
        {
            throw new InvalidDataException(
                $"File too small to be IP.BIN: {data.Length} bytes (need {IpBinSize})");
        }

        var hardwareId = DecodeAscii(data.AsSpan(0x00, 0x10)).Trim();
        if (!hardwareId.Contains("SEGA"))
        {
            throw new InvalidDataException($"Not a valid Dreamcast IP.BIN (hardware_id: \"{hardwareId}\")");
        }

        var result = new IpBinData { Raw = data[..IpBinSize], Path = path };

        foreach (var field in Fields)
        {
            var raw = data.AsSpan(field.Offset, field.Length);
            var decoded = field.Name is "product_name" or "product_name_2"
                ? Encoding.Latin1.GetString(raw)
                : DecodeAscii(raw);
            result.Fields[field.Name] = decoded.TrimEnd();
        }

        var regionRaw = result["region_code"];
        result.Regions = RegionFlags.Where(f => regionRaw.Contains(f.Key)).Select(f => f.Value).ToList();

        return result;
    }

    private static void WritePadded(byte[] data, int offset, int length, string value)
    {
        if (value.Any(c => c > 0xFF))
        {
            throw new ArgumentException($"IP.BIN fields only accept Latin-1 characters: \"{value}\"");
        }
        var encoded = Encoding.Latin1.GetBytes(value);
        for (var i = 0; i < length; i++)
        {
            data[offset + i] = i < encoded.Length ? encoded[i] : (byte)0x20;
        }
    }

    public static void Write(IpBinData fields, string outputPath)
    {
        if (fields.Raw.Length < IpBinSize)
        {
            throw new ArgumentException("fields must contain a valid Raw buffer of 2048 bytes");
        }

        var data = (byte[])fields.Raw.Clone();

        foreach (var field in Fields)
        {
            if (fields.Fields.TryGetValue(field.Name, out var value))
            {
                WritePadded(data, field.Offset, field.Length, value);
            }
        }

        if (fields.Regions != null)
        {
            var regionStr = string.Concat(
                RegionFlags.Where(f => fields.Regions.Contains(f.Value)).Select(f => f.Key));
            WritePadded(data, 0x50, 8, regionStr);
        }

        File.WriteAllBytes(outputPath, data);
    }

    public static IpBinData SetRegionFree(IpBinData fields)
    {
        fields.Regions = ["Japan", "USA", "Europe"];
        return fields;
    }

    public static IpBinData SetVgaEnabled(IpBinData fields)
    {
        var perip = fields.Fields.TryGetValue("peripherals", out var p) ? p : "00000000";
        if (!int.TryParse(perip.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var flags))
        {
            flags = 0;
        }
        flags |= 1 << 4;
        fields["peripherals"] = flags.ToString("X8", CultureInfo.InvariantCulture);
        return fields;
    }
}
