using System.Buffers.Binary;
using System.Text;

namespace Bloodborne.Formats;

/// <summary>FMG text tables, version 2 (Bloodborne): UTF-16 strings, 64-bit string offsets.</summary>
public static class Fmg
{
    private const byte SupportedVersion = 2;
    private const int HeaderSize = 0x28;
    private const int GroupSize = 16;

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
    /// A version 2 FMG holding exactly <paramref name="texts"/>, laid out as the game's own tables: header fields the
    /// layout does not determine come from <paramref name="template"/>, as do its groups (ID runs, which the game does
    /// not derive from the texts: they may start, end or hold slots without a text, stored as a zero offset). IDs of
    /// <paramref name="texts"/> outside every template group form new groups of consecutive IDs, merged into a group
    /// they touch (the game never has two adjacent groups). Strings follow their offsets in ID order, each
    /// null-terminated and unshared, then zero padding: the template's own surplus plus the 4-byte-aligned minimum.
    /// </summary>
    /// <exception cref="GameFileFormatException">The template is not a version 2 FMG.</exception>
    public static byte[] Write(ReadOnlySpan<byte> template, IReadOnlyDictionary<int, string> texts)
    {
        ArgumentNullException.ThrowIfNull(texts);
        var (ranges, templateSurplus) = ReadLayout(template);

        var known = ranges.ToList();
        var added = texts.Keys
            .Where(id => !known.Any(r => r.First <= id && id <= r.Last))
            .Order()
            .ToList();
        for (var i = 0; i < added.Count; i++)
        {
            var last = i;
            while (last + 1 < added.Count && added[last + 1] == added[last] + 1L)
            {
                last++;
            }

            ranges.Add((added[i], added[last]));
            i = last;
        }

        var groups = MergeAdjacent(ranges);
        var slotCount = groups.Sum(g => (long)g.Last - g.First + 1);
        var offsetsTable = HeaderSize + (groups.Count * (long)GroupSize);
        var poolStart = offsetsTable + (slotCount * 8);

        var pool = new MemoryStream();
        var slots = new long[slotCount];
        var slot = 0;
        foreach (var (first, last) in groups)
        {
            for (var id = (long)first; id <= last; id++, slot++)
            {
                if (texts.TryGetValue((int)id, out var text))
                {
                    slots[slot] = poolStart + pool.Length;
                    pool.Write(Encoding.Unicode.GetBytes(text));
                    pool.Write([0, 0]);
                }
            }
        }

        var end = poolStart + pool.Length;
        var length = end + MinimumPadding(end) + templateSurplus;
        if (length > int.MaxValue)
        {
            throw new GameFileFormatException("The FMG exceeds 2 GiB.");
        }

        var result = new byte[length];
        template[..HeaderSize].CopyTo(result);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(0x04), (int)length);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(0x0C), groups.Count);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(0x10), (int)slotCount);
        BinaryPrimitives.WriteInt64LittleEndian(result.AsSpan(0x18), offsetsTable);

        var firstIndex = 0;
        for (var g = 0; g < groups.Count; g++)
        {
            var entry = result.AsSpan(HeaderSize + (g * GroupSize), GroupSize);
            BinaryPrimitives.WriteInt32LittleEndian(entry, firstIndex);
            BinaryPrimitives.WriteInt32LittleEndian(entry[4..], groups[g].First);
            BinaryPrimitives.WriteInt32LittleEndian(entry[8..], groups[g].Last);
            firstIndex += (int)((long)groups[g].Last - groups[g].First + 1);
        }

        for (var i = 0; i < slots.Length; i++)
        {
            BinaryPrimitives.WriteInt64LittleEndian(result.AsSpan((int)(offsetsTable + (i * 8L))), slots[i]);
        }

        pool.ToArray().CopyTo(result, (int)poolStart);
        return result;
    }

    /// <summary>The template's group ranges, and its zero padding beyond the minimum after its last string.</summary>
    private static (List<(int First, int Last)> Ranges, long Surplus) ReadLayout(ReadOnlySpan<byte> data)
    {
        // Read validates the header and the offsets; this only needs the groups and where the strings end.
        _ = Read(data);
        var groupCount = BinaryPrimitives.ReadInt32LittleEndian(data[0x0C..]);
        var offsetsTable = BinaryPrimitives.ReadInt64LittleEndian(data[0x18..]);
        var ranges = new List<(int, int)>(groupCount);
        long slotCount = 0;
        for (var g = 0; g < groupCount; g++)
        {
            var group = data.Slice(HeaderSize + (g * GroupSize), GroupSize);
            var first = BinaryPrimitives.ReadInt32LittleEndian(group[4..]);
            var last = BinaryPrimitives.ReadInt32LittleEndian(group[8..]);
            ranges.Add((first, last));
            slotCount += (long)last - first + 1;
        }

        var end = offsetsTable + (slotCount * 8);
        for (var i = 0L; i < slotCount; i++)
        {
            var at = BinaryPrimitives.ReadInt64LittleEndian(data[(int)(offsetsTable + (i * 8))..]);
            if (at > 0)
            {
                end = Math.Max(end, at + ((BinaryText.NullTerminatedUtf16(data, at).Length + 1L) * 2));
            }
        }

        return (ranges, Math.Max(0, data.Length - end - MinimumPadding(end)));
    }

    private static List<(int First, int Last)> MergeAdjacent(List<(int First, int Last)> ranges)
    {
        var merged = new List<(int First, int Last)>(ranges.Count);
        foreach (var range in ranges.Order())
        {
            if (merged.Count > 0 && range.First <= merged[^1].Last + 1L)
            {
                merged[^1] = (merged[^1].First, Math.Max(merged[^1].Last, range.Last));
            }
            else
            {
                merged.Add(range);
            }
        }

        return merged;
    }

    /// <summary>The game pads the strings with 4 zero bytes, then to a multiple of 4.</summary>
    private static long MinimumPadding(long end) => 4 + (-(end + 4) & 3);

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
        var appended = additions.OrderBy(a => a.Key).Select(a => (a.Key, Bytes: Encoding.Unicode.GetBytes(a.Value + '\0'))).ToList();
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
