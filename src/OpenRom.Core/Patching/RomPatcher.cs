// OpenROM — Universal ROM Compression Suite
// C# port of the Dart patcher library by M5 Dev | GPL v3

using System.Buffers.Binary;
using System.Text;
using OpenRom.Core.Internal;

namespace OpenRom.Core.Patching;

/// <summary>Applies IPS, IPS32, UPS, BPS, PPF, APS (GBA/N64), EBP, DPS and xdelta patches.</summary>
public static class RomPatcher
{
    public static readonly IReadOnlySet<string> SupportedExtensions = new HashSet<string>
    {
        "ips", "ips32", "ups", "bps", "ppf", "aps", "ebp", "dps",
        "xdelta", "xdelta3", "xd", "vcdiff", "ssp", "dcp",
    };

    private static string ExtensionOf(string path) => Path.GetExtension(path).TrimStart('.').ToLowerInvariant();

    public static bool IsSspPatch(string path) => ExtensionOf(path) == "ssp";

    public static bool IsSupportedPatch(string path) => SupportedExtensions.Contains(ExtensionOf(path));

    /// <summary>Display name of the patch format, from the file extension.</summary>
    public static string? FormatName(string path) => ExtensionOf(path) switch
    {
        "ips" => "IPS",
        "ips32" => "IPS32",
        "ups" => "UPS",
        "bps" => "BPS",
        "ppf" => "PPF",
        "aps" => "APS",
        "ebp" => "EBP",
        "dps" => "DPS",
        "xdelta" or "xdelta3" or "xd" or "vcdiff" => "xdelta",
        "ssp" => "SSP (Saturn)",
        "dcp" => "DCP (Dreamcast)",
        _ => null,
    };

    /// <summary>
    /// Applies <paramref name="patchPath"/> to <paramref name="romPath"/>, writing the result to
    /// <paramref name="outputPath"/>. A "&lt;patch&gt;.json" manifest, when present, is enforced first.
    /// </summary>
    /// <exception cref="PatchException">Invalid patch, wrong ROM or failed checksum.</exception>
    public static PatchReport Apply(string patchPath, string romPath, string outputPath, bool ignoreChecksum = false)
    {
        if (!File.Exists(patchPath)) throw new PatchException($"Patch file not found: {patchPath}");
        if (!File.Exists(romPath)) throw new PatchException($"ROM file not found: {romPath}");
        if (PathUtil.PathsEqual(romPath, outputPath) || PathUtil.PathsEqual(patchPath, outputPath))
        {
            throw new PatchException("The output file must be different from the ROM and the patch.");
        }

        var manifest = PatchManifest.ReadForPatch(patchPath);
        if (manifest != null && !ignoreChecksum)
        {
            manifest.ValidateBase(romPath);
        }

        PatchReport report;
        try
        {
            report = ExtensionOf(patchPath) switch
            {
                "ips" or "ips32" => ApplyIps(patchPath, romPath, outputPath, allowTruncate: true),
                "ebp" => ApplyEbp(patchPath, romPath, outputPath),
                "ups" => ApplyUps(patchPath, romPath, outputPath, ignoreChecksum),
                "bps" => ApplyBps(patchPath, romPath, outputPath, ignoreChecksum),
                "ppf" => ApplyPpf(patchPath, romPath, outputPath, ignoreChecksum),
                "aps" => ApplyAps(patchPath, romPath, outputPath, ignoreChecksum),
                "dps" => ApplyDps(patchPath, romPath, outputPath, ignoreChecksum),
                "xdelta" or "xdelta3" or "xd" or "vcdiff" => ApplyXdelta(patchPath, romPath, outputPath, ignoreChecksum),
                var ext => throw new PatchException($"Unknown patch format: .{ext}"),
            };
        }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentException or EndOfStreamException or OverflowException)
        {
            // Offsets or lengths pointing outside the files
            throw new PatchException("Patch file is corrupted or does not match this ROM.");
        }

        if (manifest == null || ignoreChecksum) return report;
        return report with
        {
            Checks = [new PatchCheck("Base ROM (SHA-256 manifest)", CheckOutcome.Passed), .. report.Checks],
        };
    }

    private static CheckOutcome Outcome(bool ignoreChecksum) =>
        ignoreChecksum ? CheckOutcome.Skipped : CheckOutcome.Passed;

    // ---- Stream helpers ----

    /// <summary>Reads up to <paramref name="count"/> bytes (fewer only at end of file).</summary>
    private static byte[] ReadUpTo(Stream stream, int count)
    {
        var buffer = new byte[count];
        var read = stream.ReadAtLeast(buffer, count, throwOnEndOfStream: false);
        return read == count ? buffer : buffer[..read];
    }

    private static uint ReadUInt32LE(Stream stream)
    {
        Span<byte> b = stackalloc byte[4];
        stream.ReadExactly(b);
        return BinaryPrimitives.ReadUInt32LittleEndian(b);
    }

    private static void CopyBytes(Stream from, Stream to, long size)
    {
        var buffer = new byte[(int)Math.Clamp(size, 1, 1024 * 1024)];
        while (size > 0)
        {
            var read = from.Read(buffer, 0, (int)Math.Min(buffer.Length, size));
            if (read == 0) break;
            to.Write(buffer, 0, read);
            size -= read;
        }
    }

    private static void FillBytes(Stream to, long size, byte value)
    {
        var chunk = new byte[(int)Math.Clamp(size, 1, 64 * 1024)];
        Array.Fill(chunk, value);
        while (size > 0)
        {
            var n = (int)Math.Min(chunk.Length, size);
            to.Write(chunk, 0, n);
            size -= n;
        }
    }

    private static FileStream CopyRomToOutput(string romPath, string outputPath)
    {
        File.Copy(romPath, outputPath, overwrite: true);
        File.SetAttributes(outputPath, FileAttributes.Normal);
        return new FileStream(outputPath, FileMode.Open, FileAccess.ReadWrite);
    }

    // ---- IPS / IPS32 / EBP ----

    private static PatchReport ApplyIps(string patchPath, string romPath, string outputPath, bool allowTruncate)
    {
        // Magic + EOF marker: the smallest patch, one that changes nothing
        if (new FileInfo(patchPath).Length < 8)
        {
            throw new PatchException("Patch file is too small or corrupted.");
        }

        using var patch = File.OpenRead(patchPath);
        var magic = ReadUpTo(patch, 5);
        var isIps32 = magic.AsSpan().SequenceEqual("IPS32"u8);
        if (!isIps32 && !magic.AsSpan().SequenceEqual("PATCH"u8))
        {
            throw new PatchException("Not a valid IPS patch.");
        }

        long eofMarker = isIps32 ? 0x45454f46 : 0x454f46; // "EEOF" / "EOF"

        long ReadOffset()
        {
            long offset = 0;
            for (var i = 0; i < (isIps32 ? 4 : 3); i++)
            {
                var b = patch.ReadByte();
                if (b == -1) return -1;
                offset = (offset << 8) + b;
            }
            return offset;
        }

        // Records are written at their own offset on top of a copy of the ROM, so patches
        // whose records are not sorted (which the format allows) apply correctly too.
        using var output = CopyRomToOutput(romPath, outputPath);
        long lastRecordEnd = 0;

        while (true)
        {
            var offset = ReadOffset();
            if (offset == -1) break; // no EOF marker: accept what was read

            if (offset == eofMarker)
            {
                // Optional extension: a trailing offset truncates the output
                var truncateAt = allowTruncate ? ReadOffset() : -1;
                if (truncateAt != -1 && truncateAt >= lastRecordEnd && truncateAt < output.Length)
                {
                    output.SetLength(truncateAt);
                }
                break;
            }

            var b1 = patch.ReadByte();
            var b2 = patch.ReadByte();
            if (b1 == -1 || b2 == -1) break;
            var size = (b1 << 8) + b2;

            // Seeking past the end zero-fills the gap
            output.Position = offset;
            if (size == 0)
            {
                // RLE record
                b1 = patch.ReadByte();
                b2 = patch.ReadByte();
                var value = patch.ReadByte();
                if (b1 == -1 || b2 == -1 || value == -1) break;
                size = (b1 << 8) + b2;
                FillBytes(output, size, (byte)value);
            }
            else
            {
                CopyBytes(patch, output, size);
            }
            lastRecordEnd = Math.Max(lastRecordEnd, offset + size);
        }

        return new PatchReport(isIps32 ? "IPS32" : "IPS");
    }

    // EBP = IPS records followed by JSON metadata, which must not be read as a truncation offset
    private static PatchReport ApplyEbp(string patchPath, string romPath, string outputPath)
    {
        using (var patch = File.OpenRead(patchPath))
        {
            if (patch.Length < 8) throw new PatchException("Patch file is too small or corrupted.");
            if (!ReadUpTo(patch, 5).AsSpan().SequenceEqual("PATCH"u8))
            {
                throw new PatchException("Not a valid EBP patch.");
            }
        }
        ApplyIps(patchPath, romPath, outputPath, allowTruncate: false);
        return new PatchReport("EBP");
    }

    // ---- UPS / BPS ----

    /// <summary>beat / UPS variable-length integer.</summary>
    private static int DecodeNumber(byte[] data, ref int pos)
    {
        long value = 0;
        long shift = 1;
        while (true)
        {
            var x = data[pos++];
            value += (x & 0x7f) * shift;
            if ((x & 0x80) != 0) break;
            shift <<= 7;
            value += shift;
        }
        return checked((int)value);
    }

    private static PatchReport ApplyUps(string patchPath, string romPath, string outputPath, bool ignoreChecksum)
    {
        var patch = File.ReadAllBytes(patchPath);
        if (patch.Length < 18) throw new PatchException("Patch file is too small or corrupted.");
        if (!patch.AsSpan(0, 4).SequenceEqual("UPS1"u8)) throw new PatchException("Not a valid UPS patch.");

        var length = patch.Length;
        var inputCrc = BinaryPrimitives.ReadUInt32LittleEndian(patch.AsSpan(length - 12));
        var outputCrc = BinaryPrimitives.ReadUInt32LittleEndian(patch.AsSpan(length - 8));
        var patchCrc = BinaryPrimitives.ReadUInt32LittleEndian(patch.AsSpan(length - 4));

        if (!ignoreChecksum && Checksums.Crc32(patch.AsSpan(0, length - 4)) != patchCrc)
        {
            throw new PatchException("Patch file is corrupted (CRC mismatch).");
        }

        var patchPos = 4;
        var xSize = DecodeNumber(patch, ref patchPos); // source size
        var ySize = DecodeNumber(patch, ref patchPos); // output size

        var rom = File.ReadAllBytes(romPath);
        var romCrc = Checksums.Crc32(rom);

        if (rom.Length == xSize && romCrc == inputCrc)
        {
            // Forward patch
        }
        else if (rom.Length == ySize && romCrc == outputCrc)
        {
            // UPS is symmetric: applying it to the patched ROM restores the original
            (xSize, ySize) = (ySize, xSize);
            (inputCrc, outputCrc) = (outputCrc, inputCrc);
        }
        else if (!ignoreChecksum)
        {
            throw new PatchException("ROM is not compatible with this patch.");
        }

        var output = new byte[ySize];
        var outPos = 0;
        var romCursor = 0; // sequential read position in the ROM
        var offset = 0;

        void CopyFromRom(int count)
        {
            var n = Math.Clamp(rom.Length - romCursor, 0, count);
            if (n > 0)
            {
                rom.AsSpan(romCursor, n).CopyTo(output.AsSpan(outPos));
                romCursor += n;
            }
        }

        while (patchPos < length - 12)
        {
            offset += DecodeNumber(patch, ref patchPos);
            // Offsets only grow: nothing past the end of the output can be written any more
            if (offset > ySize) break;

            if (offset > outPos)
            {
                CopyFromRom(offset - outPos);
                outPos = offset;
            }

            for (var i = offset; i < ySize; i++)
            {
                var x = patch[patchPos++];
                offset++;
                if (x == 0x00) break;

                byte y = 0;
                if (i < xSize)
                {
                    y = romCursor < rom.Length ? rom[romCursor] : (byte)0;
                    romCursor++;
                }
                output[outPos++] = (byte)(x ^ y);
            }
        }

        if (ySize > outPos) CopyFromRom(ySize - outPos);

        File.WriteAllBytes(outputPath, output);

        if (!ignoreChecksum && Checksums.Crc32(output) != outputCrc)
        {
            throw new PatchException("Wrong checksum after patching.");
        }

        return ChecksumReport("UPS", ignoreChecksum);
    }

    private static PatchReport ChecksumReport(string format, bool ignoreChecksum) => new(format,
    [
        new PatchCheck("Patch (CRC32)", Outcome(ignoreChecksum)),
        new PatchCheck("Source ROM (CRC32)", Outcome(ignoreChecksum)),
        new PatchCheck("Output (CRC32)", Outcome(ignoreChecksum)),
    ]);

    private static PatchReport ApplyBps(string patchPath, string romPath, string outputPath, bool ignoreChecksum)
    {
        var patch = File.ReadAllBytes(patchPath);
        if (patch.Length < 19) throw new PatchException("Patch file is too small or corrupted.");
        if (!patch.AsSpan(0, 4).SequenceEqual("BPS1"u8)) throw new PatchException("Not a valid BPS patch.");

        var sourceCrc = BinaryPrimitives.ReadUInt32LittleEndian(patch.AsSpan(patch.Length - 12));
        var targetCrc = BinaryPrimitives.ReadUInt32LittleEndian(patch.AsSpan(patch.Length - 8));
        var patchCrc = BinaryPrimitives.ReadUInt32LittleEndian(patch.AsSpan(patch.Length - 4));

        var rom = File.ReadAllBytes(romPath);

        if (!ignoreChecksum)
        {
            if (Checksums.Crc32(patch.AsSpan(0, patch.Length - 4)) != patchCrc)
            {
                throw new PatchException("Patch file is corrupted (CRC mismatch).");
            }
            if (Checksums.Crc32(rom) != sourceCrc)
            {
                throw new PatchException("ROM is not compatible with this patch.");
            }
        }

        var patchPos = 4;
        DecodeNumber(patch, ref patchPos); // source size (the ROM is read directly)
        var targetSize = DecodeNumber(patch, ref patchPos);
        var metadataSize = DecodeNumber(patch, ref patchPos);
        patchPos += metadataSize;

        var output = new byte[targetSize];
        var outPos = 0;
        var romRelOffset = 0;
        var outRelOffset = 0;

        static int SignedOffset(int encoded) => ((encoded & 1) != 0 ? -1 : 1) * (encoded >> 1);

        while (patchPos < patch.Length - 12)
        {
            var action = DecodeNumber(patch, ref patchPos);
            var mode = action & 3;
            var count = (action >> 2) + 1;

            switch (mode)
            {
                case 0: // SOURCE_READ: copy from the ROM at the current output position
                    rom.AsSpan(outPos, count).CopyTo(output.AsSpan(outPos));
                    outPos += count;
                    break;

                case 1: // TARGET_READ: literal bytes from the patch
                    patch.AsSpan(patchPos, count).CopyTo(output.AsSpan(outPos));
                    patchPos += count;
                    outPos += count;
                    break;

                case 2: // SOURCE_COPY: copy from the ROM at a relative offset
                    romRelOffset += SignedOffset(DecodeNumber(patch, ref patchPos));
                    rom.AsSpan(romRelOffset, count).CopyTo(output.AsSpan(outPos));
                    romRelOffset += count;
                    outPos += count;
                    break;

                default: // TARGET_COPY: copy from already written output (may overlap)
                    outRelOffset += SignedOffset(DecodeNumber(patch, ref patchPos));
                    for (var k = 0; k < count; k++)
                    {
                        output[outPos++] = output[outRelOffset++];
                    }
                    break;
            }
        }

        File.WriteAllBytes(outputPath, output);

        if (!ignoreChecksum && Checksums.Crc32(output) != targetCrc)
        {
            throw new PatchException("Wrong checksum after patching.");
        }

        return ChecksumReport("BPS", ignoreChecksum);
    }

    // ---- PPF 1 / 2 / 3 ----

    private static PatchReport ApplyPpf(string patchPath, string romPath, string outputPath, bool ignoreChecksum)
    {
        using var patch = File.OpenRead(patchPath);
        var patchLen = patch.Length;
        if (patchLen < 56) throw new PatchException("Patch file is too small or corrupted.");

        var header = ReadUpTo(patch, 4);
        var version = header.AsSpan(0, 3).SequenceEqual("PPF"u8) ? header[3] - 0x30 : 0;
        if (version is < 1 or > 3) throw new PatchException("Not a valid PPF patch.");

        using var output = CopyRomToOutput(romPath, outputPath);
        var checks = new List<PatchCheck>();

        // Compares the 1024-byte block stored in the patch with the same block of the image
        void CheckBinaryBlock(long patchOffset, long romOffset)
        {
            patch.Position = patchOffset;
            var patchBlock = ReadUpTo(patch, 1024);
            output.Position = romOffset;
            var romBlock = ReadUpTo(output, 1024);
            if (!ignoreChecksum && !patchBlock.AsSpan().SequenceEqual(romBlock))
            {
                throw new PatchException("ROM is not compatible with this patch.");
            }
            checks.Add(new PatchCheck("ROM data block", Outcome(ignoreChecksum)));
        }

        // Size of the optional trailing file_id.diz block (0 = none)
        int FileIdSize()
        {
            patch.Position = patchLen - (version == 2 ? 4 : 2) - 4;
            if (!ReadUpTo(patch, 4).AsSpan().SequenceEqual(".DIZ"u8)) return 0;
            var size = version == 2 ? (long)ReadUInt32LE(patch) : patch.ReadByte() + (patch.ReadByte() << 8);
            return (int)Math.Min(size, 3072);
        }

        var dataEnd = patchLen;
        long dataStart;
        var undo = false;

        switch (version)
        {
            case 1:
                dataStart = 56;
                break;

            case 2:
                patch.Position = 56;
                var romSize = ReadUInt32LE(patch);
                if (!ignoreChecksum && romSize != new FileInfo(romPath).Length)
                {
                    throw new PatchException("ROM is not compatible with this patch.");
                }
                checks.Add(new PatchCheck("ROM size", Outcome(ignoreChecksum)));
                CheckBinaryBlock(60, 0x9320);
                if (FileIdSize() is > 0 and var idSize2) dataEnd -= 18 + idSize2 + 16 + 4;
                dataStart = 1084;
                break;

            default:
                patch.Position = 56;
                var imageType = patch.ReadByte();
                var blockCheck = patch.ReadByte() == 0x01;
                undo = patch.ReadByte() == 0x01;
                if (blockCheck) CheckBinaryBlock(60, imageType == 0x01 ? 0x80A0 : 0x9320);
                if (FileIdSize() is > 0 and var idSize3) dataEnd -= 18 + idSize3 + 16 + 2;
                dataStart = blockCheck ? 1084 : 60;
                break;
        }

        patch.Position = dataStart;
        Span<byte> offsetBytes = stackalloc byte[8];
        var offsetSize = version == 3 ? 8 : 4;

        while (patch.Position < dataEnd)
        {
            offsetBytes.Clear();
            if (patch.ReadAtLeast(offsetBytes[..offsetSize], offsetSize, throwOnEndOfStream: false) < offsetSize) break;
            var offset = BinaryPrimitives.ReadInt64LittleEndian(offsetBytes);

            var chunkSize = patch.ReadByte();
            if (chunkSize <= 0) break;
            var chunk = ReadUpTo(patch, chunkSize);
            if (undo) patch.Position += chunkSize; // skip the undo data

            output.Position = offset;
            output.Write(chunk);
        }

        return new PatchReport("PPF", checks);
    }

    // ---- APS (GBA and N64) ----

    private static PatchReport ApplyAps(string patchPath, string romPath, string outputPath, bool ignoreChecksum)
    {
        byte[] header;
        using (var patch = File.OpenRead(patchPath))
        {
            header = ReadUpTo(patch, 5);
        }

        if (header.AsSpan().StartsWith("APS10"u8)) return ApplyApsN64(patchPath, romPath, outputPath, ignoreChecksum);
        if (header.AsSpan().StartsWith("APS1"u8)) return ApplyApsGba(patchPath, romPath, outputPath, ignoreChecksum);
        throw new PatchException("Not a valid APS patch.");
    }

    private static PatchReport ApplyApsGba(string patchPath, string romPath, string outputPath, bool ignoreChecksum)
    {
        const int chunkSize = 65536;

        using var patch = File.OpenRead(patchPath);
        patch.Position = 4;
        var fileSize1 = ReadUInt32LE(patch);
        var fileSize2 = ReadUInt32LE(patch);

        using var output = CopyRomToOutput(romPath, outputPath);
        var isOriginal = false;
        var isModified = false;
        var romBuf = new byte[chunkSize];
        Span<byte> record = stackalloc byte[8];

        var bytesLeft = patch.Length - 12;
        while (bytesLeft > 0)
        {
            patch.ReadExactly(record);
            var offset = BinaryPrimitives.ReadUInt32LittleEndian(record);
            var crcOriginal = BinaryPrimitives.ReadUInt16LittleEndian(record[4..]);
            var crcModified = BinaryPrimitives.ReadUInt16LittleEndian(record[6..]);

            var patchChunk = ReadUpTo(patch, chunkSize);
            if (patchChunk.Length < chunkSize) throw new PatchException("Not a valid APS patch.");
            bytesLeft -= 8 + chunkSize;

            Array.Clear(romBuf);
            output.Position = offset;
            output.ReadAtLeast(romBuf, chunkSize, throwOnEndOfStream: false);

            var crc = Checksums.Crc16(romBuf);
            if (crc == crcOriginal) isOriginal = true;
            else if (crc == crcModified) isModified = true;
            else if (!ignoreChecksum) throw new PatchException("ROM is not compatible with this patch.");

            // Chunks matching both directions cannot come from one consistent ROM
            if (isOriginal && isModified) throw new PatchException("Not a valid APS patch.");

            for (var i = 0; i < chunkSize; i++) romBuf[i] ^= patchChunk[i];
            output.Position = offset;
            output.Write(romBuf);
        }

        // The XOR is symmetric: the patch converts either ROM into the other one
        if (isOriginal) output.SetLength(fileSize2);
        else if (isModified) output.SetLength(fileSize1);

        return new PatchReport("APS", [new PatchCheck("ROM (CRC16)", Outcome(ignoreChecksum))]);
    }

    private static PatchReport ApplyApsN64(string patchPath, string romPath, string outputPath, bool ignoreChecksum)
    {
        using var patch = File.OpenRead(patchPath);
        patch.Position = 5;

        var patchType = patch.ReadByte(); // 0 = simple, 1 = N64 (carries the ROM header)
        var encoding = patch.ReadByte(); // 0 = simple
        if (patchType is not (0 or 1) || encoding != 0) throw new PatchException("Not a valid APS patch.");
        patch.Position += 50; // description

        var validatesRomHeader = patchType == 1;
        if (validatesRomHeader)
        {
            var endianness = patch.ReadByte();
            var cartId = (patch.ReadByte() << 8) + patch.ReadByte();
            var country = patch.ReadByte();
            var crc = ReadUpTo(patch, 8);
            patch.Position += 5; // reserved

            if (!ignoreChecksum && !N64HeaderMatches(romPath, endianness, cartId, country, crc))
            {
                throw new PatchException("ROM is not compatible with this patch.");
            }
        }

        var outSize = ReadUInt32LE(patch);

        using var output = CopyRomToOutput(romPath, outputPath);
        while (patch.Position < patch.Length)
        {
            var offset = ReadUInt32LE(patch);
            var size = patch.ReadByte();
            if (size == -1) break;

            output.Position = offset;
            if (size != 0)
            {
                output.Write(ReadUpTo(patch, size));
            }
            else
            {
                // RLE record
                var value = patch.ReadByte();
                var count = patch.ReadByte();
                if (value == -1 || count == -1) break;
                FillBytes(output, count, (byte)value);
            }
        }
        output.SetLength(outSize);

        return new PatchReport(
            "APS",
            validatesRomHeader ? [new PatchCheck("ROM header", Outcome(ignoreChecksum))] : []);
    }

    /// <param name="endianness">1 = big-endian (.z64), 0 = byte-swapped (.v64).</param>
    private static bool N64HeaderMatches(string romPath, int endianness, int cartId, int country, byte[] crc)
    {
        using var rom = File.OpenRead(romPath);
        var header = ReadUpTo(rom, 0x40);
        if (header.Length < 0x40) return false;

        if (header[0] != (endianness == 1 ? 0x80 : 0x37)) return false;

        var romCartId = endianness == 1 ? (header[0x3c] << 8) + header[0x3d] : header[0x3c] + (header[0x3d] << 8);
        if (romCartId != cartId) return false;

        if (header[endianness == 1 ? 0x3e : 0x3f] != country) return false;

        var romCrc = header[0x10..0x18];
        if (endianness == 0)
        {
            for (var i = 0; i < romCrc.Length; i += 2) (romCrc[i], romCrc[i + 1]) = (romCrc[i + 1], romCrc[i]);
        }
        return romCrc.AsSpan().SequenceEqual(crc);
    }

    // ---- DPS ----

    private static PatchReport ApplyDps(string patchPath, string romPath, string outputPath, bool ignoreChecksum)
    {
        using var patch = File.OpenRead(patchPath);
        if (patch.Length < 136) throw new PatchException("Patch file is too small or corrupted.");

        var header = new byte[198];
        patch.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
        if (header[193] != 1) throw new PatchException("Not a valid DPS patch.");

        var romLength = new FileInfo(romPath).Length;
        if (!ignoreChecksum && BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(194)) != romLength)
        {
            throw new PatchException("ROM is not compatible with this patch.");
        }

        using var rom = File.OpenRead(romPath);
        using var output = File.Create(outputPath);
        Span<byte> record = stackalloc byte[5];

        while (patch.ReadAtLeast(record, record.Length, throwOnEndOfStream: false) == record.Length)
        {
            output.Position = BinaryPrimitives.ReadUInt32LittleEndian(record[1..]);
            switch (record[0])
            {
                case 0: // copy from the source ROM
                    rom.Position = ReadUInt32LE(patch);
                    CopyBytes(rom, output, ReadUInt32LE(patch));
                    break;

                case 1: // data enclosed in the patch
                    CopyBytes(patch, output, ReadUInt32LE(patch));
                    break;
            }
        }

        return new PatchReport("DPS", [new PatchCheck("ROM size", Outcome(ignoreChecksum))]);
    }

    // ---- xdelta (external tool) ----

    private static readonly string[] Xdelta1Magics =
        ["%XDELTA%", "%XDZ000%", "%XDZ001%", "%XDZ002%", "%XDZ003%", "%XDZ004%"];

    internal static string RequireXdelta3()
    {
        var binary = AppConfig.GetToolPath("xdelta3");
        if (!File.Exists(binary))
        {
            throw new PatchException(
                "xdelta3 binary not found. Put xdelta3.exe in assets\\windows or set its path in config.json.");
        }
        return binary;
    }

    private static PatchReport ApplyXdelta(string patchPath, string romPath, string outputPath, bool ignoreChecksum)
    {
        using (var patch = File.OpenRead(patchPath))
        {
            if (Xdelta1Magics.Contains(Encoding.Latin1.GetString(ReadUpTo(patch, 8))))
            {
                throw new PatchException("XDelta1 patches are not supported.");
            }
        }

        var binary = RequireXdelta3();

        List<string> args = ["-d", "-f"];
        if (ignoreChecksum) args.Add("-n");
        args.AddRange(["-s", romPath, patchPath, outputPath]);

        var result = ProcessRunner.Run(binary, args);
        if (result.ExitCode != 0)
        {
            var err = result.StdErr.Trim();
            throw new PatchException(err.Contains("source size")
                ? "ROM is not compatible with this patch."
                : $"xdelta3 failed: {err}");
        }

        return new PatchReport("xdelta", [new PatchCheck("VCDIFF integrity", Outcome(ignoreChecksum))]);
    }

    /// <summary>
    /// Applies a Sega Saturn .ssp patch with the bundled saturn-patcher tool.
    /// The BIN (track 1 of the disc image) is modified in place.
    /// </summary>
    /// <returns>The tool's output.</returns>
    public static string ApplySsp(string sspPath, string binPath)
    {
        var tool = AppConfig.GetToolPath("saturn-patcher");
        if (!File.Exists(tool))
        {
            throw new PatchException(
                "saturn-patcher binary not found. Put saturn-patcher.exe in assets\\windows or set its path in config.json.");
        }
        if (!File.Exists(sspPath)) throw new PatchException($"SSP file not found: {sspPath}");
        if (!File.Exists(binPath)) throw new PatchException($"BIN file not found: {binPath}");

        var result = ProcessRunner.Run(tool, [sspPath, binPath]);
        if (result.ExitCode == 0) return result.StdOut.Trim();

        var err = result.StdErr.Trim();
        throw new PatchException(err.Length > 0 ? err : $"saturn-patcher exited with code {result.ExitCode}");
    }
}
