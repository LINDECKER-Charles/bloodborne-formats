using System.Buffers.Binary;

namespace Bloodborne.Formats;

/// <summary>FMG text tables, version 2 (Bloodborne): UTF-16 strings, 64-bit string offsets.</summary>
public static class Fmg
{
    private const byte SupportedVersion = 2;

    /// <summary>The table's texts by ID; IDs without a text are left out.</summary>
    public static IReadOnlyDictionary<int, string> Read(ReadOnlySpan<byte> data)
    {
        if (data.Length < 0x28 || data[0x01] != 0 || data[0x02] != SupportedVersion)
        {
            throw new GameFileFormatException("Not a little-endian version 2 FMG.");
        }

        var groupCount = BinaryPrimitives.ReadInt32LittleEndian(data[0x0C..]);
        var offsetsTable = BinaryPrimitives.ReadInt64LittleEndian(data[0x18..]);
        if (groupCount < 0 || 0x28L + (groupCount * 16L) > data.Length || offsetsTable < 0x28 || offsetsTable > data.Length)
        {
            throw new GameFileFormatException("FMG groups or string offsets lie outside the file.");
        }

        var texts = new Dictionary<int, string>();
        for (var g = 0; g < groupCount; g++)
        {
            var group = data.Slice(0x28 + (g * 16), 16);
            var firstIndex = BinaryPrimitives.ReadInt32LittleEndian(group);
            var firstId = BinaryPrimitives.ReadInt32LittleEndian(group[4..]);
            var lastId = BinaryPrimitives.ReadInt32LittleEndian(group[8..]);
            for (var id = firstId; id <= lastId; id++)
            {
                var slot = offsetsTable + ((firstIndex + (long)(id - firstId)) * 8);
                if (slot + 8 > data.Length)
                {
                    throw new GameFileFormatException($"FMG string offset of {id} lies outside the file.");
                }

                var at = BinaryPrimitives.ReadInt64LittleEndian(data[(int)slot..]);
                if (at > 0)
                {
                    texts[id] = BinaryText.NullTerminatedUtf16(data, at);
                }
            }
        }

        return texts;
    }
}
