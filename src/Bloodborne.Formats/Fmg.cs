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
    /// <summary>
    /// The FMG <paramref name="fmg"/> with <paramref name="additions"/> for IDs that have no text yet. Everything else
    /// is kept as the game wrote it: groups, empty slots, strings and the bytes after them. An ID inside a group fills
    /// its empty slot; the others form new groups, in ID order, and their strings follow the existing ones. With no
    /// additions, the result is <paramref name="fmg"/> itself, byte for byte (true of every FMG of the game).
    /// </summary>
    public static byte[] AddTexts(ReadOnlySpan<byte> fmg, IReadOnlyDictionary<int, string> additions)
    {
        ArgumentNullException.ThrowIfNull(additions);
        var existing = Read(fmg);
        var groupCount = BinaryPrimitives.ReadInt32LittleEndian(fmg[0x0C..]);
        var slotCount = BinaryPrimitives.ReadInt32LittleEndian(fmg[0x10..]);
        var offsetsTable = (int)BinaryPrimitives.ReadInt64LittleEndian(fmg[0x18..]);
        var stringsStart = offsetsTable + (slotCount * 8);
        if (stringsStart > fmg.Length)
        {
            throw new GameFileFormatException("FMG string offsets lie outside the file.");
        }

        var groups = new List<Group>();
        for (var g = 0; g < groupCount; g++)
        {
            var record = fmg.Slice(0x28 + (g * 16), 16);
            var firstIndex = BinaryPrimitives.ReadInt32LittleEndian(record);
            var first = BinaryPrimitives.ReadInt32LittleEndian(record[4..]);
            var last = BinaryPrimitives.ReadInt32LittleEndian(record[8..]);
            var slots = new long[last - first + 1];
            for (var i = 0; i < slots.Length; i++)
            {
                slots[i] = BinaryPrimitives.ReadInt64LittleEndian(fmg[(offsetsTable + ((firstIndex + i) * 8))..]);
            }

            groups.Add(new Group(first, last, slots, BinaryPrimitives.ReadInt32LittleEndian(record[12..]), []));
        }

        var outside = new List<int>();
        foreach (var id in additions.Keys.Order())
        {
            if (existing.ContainsKey(id))
            {
                throw new ArgumentException($"FMG text {id} already exists.", nameof(additions));
            }

            var group = groups.FirstOrDefault(g => g.First <= id && id <= g.Last);
            if (group is null)
            {
                outside.Add(id);
            }
            else
            {
                group.Added[id - group.First] = additions[id];
            }
        }

        for (var i = 0; i < outside.Count; i++)
        {
            if (i > 0 && outside[i] == outside[i - 1] + 1)
            {
                var run = groups[^1];
                groups[^1] = run with { Last = outside[i], Slots = new long[run.Slots.Length + 1] };
            }
            else
            {
                groups.Add(new Group(outside[i], outside[i], new long[1], 0, []));
            }

            groups[^1].Added[outside[i] - groups[^1].First] = additions[outside[i]];
        }

        groups.Sort((a, b) => a.First.CompareTo(b.First));
        var newSlotCount = groups.Sum(g => g.Slots.Length);
        var newOffsetsTable = 0x28 + (groups.Count * 16);
        var shift = newOffsetsTable + (newSlotCount * 8) - stringsStart;
        var strings = fmg[stringsStart..];
        var appended = additions.OrderBy(a => a.Key).Select(a => (a.Key, Bytes: System.Text.Encoding.Unicode.GetBytes(a.Value + '\0'))).ToList();
        var output = new byte[stringsStart + shift + strings.Length + appended.Sum(a => a.Bytes.Length)];
        fmg[..0x28].CopyTo(output);
        strings.CopyTo(output.AsSpan(stringsStart + shift));
        var at = stringsStart + shift + strings.Length;
        var placed = new Dictionary<int, long>();
        foreach (var (id, bytes) in appended)
        {
            placed[id] = at;
            bytes.CopyTo(output, at);
            at += bytes.Length;
        }

        var index = 0;
        for (var g = 0; g < groups.Count; g++)
        {
            var group = groups[g];
            var record = output.AsSpan(0x28 + (g * 16), 16);
            BinaryPrimitives.WriteInt32LittleEndian(record, index);
            BinaryPrimitives.WriteInt32LittleEndian(record[4..], group.First);
            BinaryPrimitives.WriteInt32LittleEndian(record[8..], group.Last);
            BinaryPrimitives.WriteInt32LittleEndian(record[12..], group.Unknown);
            for (var i = 0; i < group.Slots.Length; i++, index++)
            {
                var offset = group.Added.ContainsKey(i) ? placed[group.First + i] : group.Slots[i] == 0 ? 0 : group.Slots[i] + shift;
                BinaryPrimitives.WriteInt64LittleEndian(output.AsSpan(newOffsetsTable + (index * 8)), offset);
            }
        }

        BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(0x04), output.Length);
        BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(0x0C), groups.Count);
        BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(0x10), newSlotCount);
        BinaryPrimitives.WriteInt64LittleEndian(output.AsSpan(0x18), newOffsetsTable);
        return output;
    }

    /// <summary>A group of consecutive IDs: their string offsets, and the texts added to its slots (by slot).</summary>
    private sealed record Group(int First, int Last, long[] Slots, int Unknown, Dictionary<int, string> Added);
}
