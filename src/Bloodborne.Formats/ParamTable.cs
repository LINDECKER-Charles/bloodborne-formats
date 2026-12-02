using System.Buffers.Binary;
using System.Text;

namespace Bloodborne.Formats;

/// <summary>A row to add to a table: its ID, its data (the layout's row size) and, if wanted, its name.</summary>
public sealed record NewParamRow(int Id, ReadOnlyMemory<byte> Data, string? Name = null);

/// <summary>
/// A PARAM table in Bloodborne's layout (little-endian, 64-bit data offsets, 24-byte row headers at 0x40),
/// read over a writable buffer: rows are views, so setting a field changes the table in place.
/// </summary>
public sealed class ParamTable
{
    private const int RowHeadersOffset = 0x40;
    private const int RowHeaderSize = 24;
    private const byte LongDataOffsets = 0x04;
    private const byte UnicodeNames = 0x01;

    private readonly Dictionary<int, ParamRow> _byId;

    private ParamTable(ParamLayout layout, IReadOnlyList<ParamRow> rows)
    {
        Layout = layout;
        Rows = rows;
        _byId = rows.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First());
    }

    public ParamLayout Layout { get; }

    public IReadOnlyList<ParamRow> Rows { get; }

    public ParamRow? Find(int id) => _byId.GetValueOrDefault(id);

    /// <summary>The PARAM type name in a table's header, to pick its PARAMDEF.</summary>
    public static string ReadParamType(ReadOnlySpan<byte> data)
    {
        if (data.Length < RowHeadersOffset)
        {
            throw new GameFileFormatException("PARAM too short.");
        }

        return BinaryText.FixedAscii(data.Slice(0x0C, 0x20));
    }

    /// <param name="data">The table's bytes (a writable slice of its archive).</param>
    /// <param name="layout">The row layout from the table's PARAMDEF.</param>
    /// <exception cref="GameFileFormatException">The table is not of the layout's type, or its rows do not have the layout's size.</exception>
    public static ParamTable Read(Memory<byte> data, ParamLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        var span = data.Span;
        var paramType = ReadParamType(span);
        if (paramType != layout.ParamType)
        {
            throw new GameFileFormatException($"PARAM is {paramType}, the layout is for {layout.ParamType}.");
        }

        if (span[0x2C] != 0 || span[0x2D] != LongDataOffsets)
        {
            throw new GameFileFormatException(
                $"PARAM {paramType}: unsupported header (endianness 0x{span[0x2C]:X2}, format 0x{span[0x2D]:X2}).");
        }

        var count = BinaryPrimitives.ReadUInt16LittleEndian(span[0x0A..]);
        if (RowHeadersOffset + (count * RowHeaderSize) > span.Length)
        {
            throw new GameFileFormatException($"PARAM {paramType}: {count} row headers do not fit the table.");
        }

        var rows = new ParamRow[count];
        for (var i = 0; i < count; i++)
        {
            var header = span.Slice(RowHeadersOffset + (i * RowHeaderSize), RowHeaderSize);
            var id = BinaryPrimitives.ReadInt32LittleEndian(header);
            var offset = BinaryPrimitives.ReadInt64LittleEndian(header[8..]);
            if (offset < RowHeadersOffset || offset + layout.RowSize > span.Length)
            {
                throw new GameFileFormatException($"PARAM {paramType}: row {id} lies outside the table.");
            }

            rows[i] = new ParamRow(id, (int)offset, data.Slice((int)offset, layout.RowSize), layout);
        }

        CheckRowStride(rows, layout);
        return new ParamTable(layout, rows);
    }

    /// <summary>
    /// The table's bytes with <paramref name="added"/> rows inserted, every existing row's header fields and data
    /// untouched. The game's layout is recomputed: row headers at 0x40 (24 bytes each), row data right after them in
    /// header order with no padding, then the row names back to back in header order (UTF-16 null-terminated, or
    /// Shift-JIS when bit 0 of byte 0x2E is clear; offset 0 for a row without name), then the table's own trailing
    /// zero padding unchanged. Header fields updated: 0x00 (end of the data, start of the names), 0x0A (row count)
    /// and 0x30 (start of the data). A new row goes before the first existing row with a greater ID, which keeps a
    /// sorted table sorted (17 tables of the game are not sorted: they stay as they are).
    /// </summary>
    /// <exception cref="GameFileFormatException">An ID is already in the table (or added twice), or a row does not have the layout's size.</exception>
    public static byte[] InsertRows(ReadOnlySpan<byte> table, ParamLayout layout, IReadOnlyList<NewParamRow> added)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(added);
        var rows = ReadStored(table, layout, out var unicode, out var tailStart);

        var seen = rows.Select(r => r.Id).ToHashSet();
        foreach (var row in added.OrderBy(r => r.Id))
        {
            if (!seen.Add(row.Id))
            {
                throw new GameFileFormatException($"PARAM {layout.ParamType}: row {row.Id} already exists.");
            }

            if (row.Data.Length != layout.RowSize)
            {
                throw new GameFileFormatException(
                    $"PARAM {layout.ParamType}: new row {row.Id} has {row.Data.Length} bytes, its rows have {layout.RowSize}.");
            }

            var name = row.Name is null ? null : EncodeName(row.Name, unicode);
            var at = rows.FindIndex(r => r.Id > row.Id);
            rows.Insert(at < 0 ? rows.Count : at, new StoredRow(row.Id, row.Data.ToArray(), name));
        }

        if (rows.Count > ushort.MaxValue)
        {
            throw new GameFileFormatException($"PARAM {layout.ParamType}: {rows.Count} rows do not fit a table.");
        }

        var dataStart = RowHeadersOffset + ((long)rows.Count * RowHeaderSize);
        var namesStart = dataStart + ((long)rows.Count * layout.RowSize);
        var names = new MemoryStream();
        var nameOffsets = new long[rows.Count];
        for (var i = 0; i < rows.Count; i++)
        {
            if (rows[i].Name is { } name)
            {
                nameOffsets[i] = namesStart + names.Length;
                names.Write(name);
            }
        }

        var tail = table[tailStart..];
        var result = new byte[namesStart + names.Length + tail.Length];
        table[..RowHeadersOffset].CopyTo(result);
        BinaryPrimitives.WriteUInt32LittleEndian(result, (uint)namesStart);
        BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(0x0A), (ushort)rows.Count);
        BinaryPrimitives.WriteInt64LittleEndian(result.AsSpan(0x30), dataStart);
        for (var i = 0; i < rows.Count; i++)
        {
            var rowOffset = dataStart + ((long)i * layout.RowSize);
            var header = result.AsSpan(RowHeadersOffset + (i * RowHeaderSize), RowHeaderSize);
            BinaryPrimitives.WriteInt32LittleEndian(header, rows[i].Id);
            BinaryPrimitives.WriteInt64LittleEndian(header[8..], rowOffset);
            BinaryPrimitives.WriteInt64LittleEndian(header[16..], nameOffsets[i]);
            rows[i].Data.CopyTo(result, (int)rowOffset);
        }

        names.ToArray().CopyTo(result, (int)namesStart);
        tail.CopyTo(result.AsSpan((int)(namesStart + names.Length)));
        return result;
    }

    private sealed record StoredRow(int Id, byte[] Data, byte[]? Name);

    /// <summary>The rows in header order with their raw names, and where the name pool ends (the trailing padding starts).</summary>
    private static List<StoredRow> ReadStored(ReadOnlySpan<byte> span, ParamLayout layout, out bool unicode, out int tailStart)
    {
        var paramType = ReadParamType(span);
        if (paramType != layout.ParamType)
        {
            throw new GameFileFormatException($"PARAM is {paramType}, the layout is for {layout.ParamType}.");
        }

        if (span[0x2C] != 0 || span[0x2D] != LongDataOffsets)
        {
            throw new GameFileFormatException(
                $"PARAM {paramType}: unsupported header (endianness 0x{span[0x2C]:X2}, format 0x{span[0x2D]:X2}).");
        }

        unicode = (span[0x2E] & UnicodeNames) != 0;
        var count = BinaryPrimitives.ReadUInt16LittleEndian(span[0x0A..]);
        if (RowHeadersOffset + (count * RowHeaderSize) > span.Length)
        {
            throw new GameFileFormatException($"PARAM {paramType}: {count} row headers do not fit the table.");
        }

        var rows = new List<StoredRow>(count);
        long namesEnd = BinaryPrimitives.ReadUInt32LittleEndian(span);
        for (var i = 0; i < count; i++)
        {
            var header = span.Slice(RowHeadersOffset + (i * RowHeaderSize), RowHeaderSize);
            var id = BinaryPrimitives.ReadInt32LittleEndian(header);
            var offset = BinaryPrimitives.ReadInt64LittleEndian(header[8..]);
            var nameOffset = BinaryPrimitives.ReadInt64LittleEndian(header[16..]);
            if (offset < RowHeadersOffset || offset + layout.RowSize > span.Length)
            {
                throw new GameFileFormatException($"PARAM {paramType}: row {id} lies outside the table.");
            }

            byte[]? name = null;
            if (nameOffset > 0)
            {
                var length = NameLength(span, nameOffset, unicode);
                name = span.Slice((int)nameOffset, length).ToArray();
                namesEnd = Math.Max(namesEnd, nameOffset + length);
            }

            rows.Add(new StoredRow(id, span.Slice((int)offset, layout.RowSize).ToArray(), name));
        }

        tailStart = (int)Math.Min(namesEnd, span.Length);
        return rows;
    }

    /// <summary>Byte length of the name at <paramref name="offset"/>, terminator included.</summary>
    private static int NameLength(ReadOnlySpan<byte> span, long offset, bool unicode)
    {
        var step = unicode ? 2 : 1;
        for (var at = offset; at + step <= span.Length; at += step)
        {
            if (span.Slice((int)at, step).IndexOfAnyExcept((byte)0) < 0)
            {
                return (int)(at + step - offset);
            }
        }

        throw new GameFileFormatException($"PARAM name at 0x{offset:X} is not terminated.");
    }

    private static byte[] EncodeName(string name, bool unicode) =>
        [.. unicode ? Encoding.Unicode.GetBytes(name) : BinaryText.ShiftJisBytes(name), .. new byte[unicode ? 2 : 1]];

    /// <summary>Rows packed back to back prove the layout's row size; a wrong PARAMDEF fails here.</summary>
    private static void CheckRowStride(ParamRow[] rows, ParamLayout layout)
    {
        var offsets = rows.Select(r => r.Offset).Distinct().Order().ToArray();
        for (var i = 1; i < offsets.Length; i++)
        {
            var stride = offsets[i] - offsets[i - 1];
            if (stride != layout.RowSize)
            {
                throw new GameFileFormatException(
                    $"PARAM {layout.ParamType}: rows are {stride} bytes apart, its PARAMDEF describes {layout.RowSize}-byte rows.");
            }
        }
    }
}

/// <summary>A row of a <see cref="ParamTable"/>, read and written through its layout.</summary>
public sealed class ParamRow
{
    private readonly Memory<byte> _data;
    private readonly ParamLayout _layout;

    internal ParamRow(int id, int offset, Memory<byte> data, ParamLayout layout)
    {
        Id = id;
        Offset = offset;
        _data = data;
        _layout = layout;
    }

    public int Id { get; }

    /// <summary>Offset of the row's data in its table.</summary>
    public int Offset { get; }

    public ReadOnlySpan<byte> Data => _data.Span;

    public long GetInteger(string fieldName) => GetInteger(_layout[fieldName]);

    public long GetInteger(FieldLayout field)
    {
        ArgumentNullException.ThrowIfNull(field);
        var span = _data.Span[field.Offset..];
        if (field.IsBitField)
        {
            return (long)((ReadUnit(span, field) >> field.BitOffset) & Mask(field.BitSize));
        }

        return field.Field.StorageType switch
        {
            "s8" => (sbyte)span[0],
            "u8" or "dummy8" when field.Size == 1 => span[0],
            "s16" => BinaryPrimitives.ReadInt16LittleEndian(span),
            "u16" => BinaryPrimitives.ReadUInt16LittleEndian(span),
            "s32" => BinaryPrimitives.ReadInt32LittleEndian(span),
            "u32" => BinaryPrimitives.ReadUInt32LittleEndian(span),
            _ => throw new InvalidOperationException($"{_layout.ParamType}.{field.Field.Name} is {field.Field.StorageType}, not an integer."),
        };
    }

    public float GetSingle(string fieldName) => GetSingle(_layout[fieldName]);

    public float GetSingle(FieldLayout field)
    {
        ArgumentNullException.ThrowIfNull(field);
        return field.Field.StorageType == "f32"
            ? BinaryPrimitives.ReadSingleLittleEndian(_data.Span[field.Offset..])
            : throw new InvalidOperationException($"{_layout.ParamType}.{field.Field.Name} is {field.Field.StorageType}, not f32.");
    }

    public bool GetFlag(string fieldName) => GetInteger(fieldName) != 0;

    public void SetFlag(string fieldName, bool value)
    {
        var field = _layout[fieldName];
        if (field.Field.BitSize != 1)
        {
            throw new InvalidOperationException($"{_layout.ParamType}.{fieldName} is not a 1-bit flag.");
        }

        SetBits(field, value ? 1UL : 0UL);
    }

    public void SetInteger(string fieldName, long value) => SetInteger(_layout[fieldName], value);

    /// <summary>Writes an integer field in place, bit fields included, refusing a value its storage type cannot hold.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value does not fit the field.</exception>
    public void SetInteger(FieldLayout field, long value)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (field.IsBitField)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            SetBits(field, (ulong)value);
            return;
        }

        (long Min, long Max) range = field.Field.StorageType switch
        {
            "s8" => (sbyte.MinValue, sbyte.MaxValue),
            "u8" => (byte.MinValue, byte.MaxValue),
            "s16" => (short.MinValue, short.MaxValue),
            "u16" => (ushort.MinValue, ushort.MaxValue),
            "s32" => (int.MinValue, int.MaxValue),
            "u32" => (uint.MinValue, uint.MaxValue),
            _ => throw new InvalidOperationException($"{_layout.ParamType}.{field.Field.Name} is {field.Field.StorageType}, not an integer."),
        };
        if (value < range.Min || value > range.Max)
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, $"{field.Field.Name} is {field.Field.StorageType}.");
        }

        var span = _data.Span[field.Offset..];
        switch (field.Size)
        {
            case 1: span[0] = (byte)value; break;
            case 2: BinaryPrimitives.WriteUInt16LittleEndian(span, (ushort)value); break;
            default: BinaryPrimitives.WriteUInt32LittleEndian(span, (uint)value); break;
        }
    }

    /// <summary>Writes an <c>f32</c> field in place.</summary>
    public void SetSingle(string fieldName, float value)
    {
        var field = _layout[fieldName];
        if (field.Field.StorageType != "f32")
        {
            throw new InvalidOperationException($"{_layout.ParamType}.{fieldName} is {field.Field.StorageType}, not f32.");
        }

        BinaryPrimitives.WriteSingleLittleEndian(_data.Span[field.Offset..], value);
    }

    /// <summary>Writes a bit field, leaving the other bits of its storage unit untouched.</summary>
    public void SetBits(FieldLayout field, ulong value)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (!field.IsBitField)
        {
            throw new InvalidOperationException($"{_layout.ParamType}.{field.Field.Name} is not a bit field.");
        }

        var mask = Mask(field.BitSize);
        if (value > mask)
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, $"{field.Field.Name} holds {field.BitSize} bits.");
        }

        var span = _data.Span[field.Offset..];
        var unit = (ReadUnit(span, field) & ~(mask << field.BitOffset)) | (value << field.BitOffset);
        switch (field.Size)
        {
            case 1: span[0] = (byte)unit; break;
            case 2: BinaryPrimitives.WriteUInt16LittleEndian(span, (ushort)unit); break;
            default: BinaryPrimitives.WriteUInt32LittleEndian(span, (uint)unit); break;
        }
    }

    private static ulong ReadUnit(ReadOnlySpan<byte> span, FieldLayout field) => field.Size switch
    {
        1 => span[0],
        2 => BinaryPrimitives.ReadUInt16LittleEndian(span),
        4 => BinaryPrimitives.ReadUInt32LittleEndian(span),
        _ => throw new InvalidOperationException($"Bit field {field.Field.Name} has a {field.Size}-byte unit."),
    };

    private static ulong Mask(int bits) => bits >= 64 ? ulong.MaxValue : (1UL << bits) - 1;
}
