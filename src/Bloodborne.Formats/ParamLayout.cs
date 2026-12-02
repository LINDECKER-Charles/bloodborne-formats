namespace Bloodborne.Formats;

/// <summary>Where a field sits in a row.</summary>
/// <param name="Field">The PARAMDEF field.</param>
/// <param name="Offset">Byte offset in the row (of the storage unit, for a bit field).</param>
/// <param name="Size">Bytes of the field (of the storage unit, for a bit field).</param>
/// <param name="BitOffset">First bit in the storage unit (0 = least significant), for a bit field.</param>
public sealed record FieldLayout(ParamDefField Field, int Offset, int Size, int BitOffset)
{
    public bool IsBitField => Field.BitSize is not null;

    public int BitSize => Field.BitSize ?? Size * 8;
}

/// <summary>
/// The byte layout of a row, computed from its PARAMDEF. Bit fields fill a storage unit of their type's width
/// (8 bits for u8/s8/dummy8, 16 for u16/s16, 32 for u32/s32) from its least significant bit; a bit field that
/// does not fit the current unit, or whose width differs, starts a new one. Checked against every param of
/// the game: the computed row size equals the row stride of all 65 tables.
/// </summary>
public sealed class ParamLayout
{
    private readonly Dictionary<string, FieldLayout> _byName;

    private ParamLayout(string paramType, IReadOnlyList<FieldLayout> fields, int rowSize)
    {
        ParamType = paramType;
        Fields = fields;
        RowSize = rowSize;
        _byName = fields
            .GroupBy(f => f.Field.Name, StringComparer.Ordinal)
            .Where(g => g.Count() == 1)
            .ToDictionary(g => g.Key, g => g.Single(), StringComparer.Ordinal);
    }

    public string ParamType { get; }

    public IReadOnlyList<FieldLayout> Fields { get; }

    public int RowSize { get; }

    public FieldLayout this[string fieldName] =>
        _byName.TryGetValue(fieldName, out var field)
            ? field
            : throw new KeyNotFoundException($"{ParamType} has no field \"{fieldName}\" (or several with that name).");

    public static ParamLayout Compute(ParamDef def)
    {
        ArgumentNullException.ThrowIfNull(def);
        return Compute(def.ParamType, def.Fields);
    }

    public static ParamLayout Compute(string paramType, IReadOnlyList<ParamDefField> fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        var layouts = new List<FieldLayout>(fields.Count);
        var offset = 0;
        var unitBits = 0;   // width of the open bit-field unit, 0 when none is open
        var usedBits = 0;

        foreach (var field in fields)
        {
            if (field.BitSize is { } bits)
            {
                var width = UnitBits(field, paramType);
                if (bits > width)
                {
                    throw new GameFileFormatException($"{paramType}.{field.Name}: {bits} bits in a {width}-bit {field.StorageType}.");
                }

                if (unitBits != width || usedBits + bits > unitBits)
                {
                    offset += unitBits / 8;
                    unitBits = width;
                    usedBits = 0;
                }

                layouts.Add(new FieldLayout(field, offset, width / 8, usedBits));
                usedBits += bits;
                continue;
            }

            offset += unitBits / 8;
            unitBits = usedBits = 0;
            layouts.Add(new FieldLayout(field, offset, field.ByteCount, 0));
            offset += field.ByteCount;
        }

        offset += unitBits / 8;
        return new ParamLayout(paramType, layouts, offset);
    }

    private static int UnitBits(ParamDefField field, string paramType) => field.StorageType switch
    {
        "u8" or "s8" or "dummy8" => 8,
        "u16" or "s16" => 16,
        "u32" or "s32" => 32,
        _ => throw new GameFileFormatException($"{paramType}.{field.Name}: no bit fields of type {field.StorageType}."),
    };
}
