using System.Buffers.Binary;
using System.Globalization;

namespace Bloodborne.Formats;

/// <summary>One field of a PARAMDEF.</summary>
/// <param name="Name">Internal name without bit size or array suffix (<c>isAutoReplenish</c>).</param>
/// <param name="StorageType">Storage type: s8, u8, s16, u16, s32, u32, f32, dummy8, fixstr, fixstrW.</param>
/// <param name="EnumType">The editor's type, often an enum name (<c>EQUIP_BOOL</c>); equals the storage type otherwise.</param>
/// <param name="ByteCount">Bytes the field takes (the storage unit for a bit field).</param>
/// <param name="BitSize">Bits of a bit field, or null for a whole field.</param>
/// <param name="ArrayLength">Element count of an array field (<c>pad[2]</c>), or null.</param>
/// <param name="DisplayName">Name shown by FromSoftware's editor (Japanese).</param>
/// <param name="Description">Editor description (Japanese).</param>
public sealed record ParamDefField(
    string Name,
    string StorageType,
    string EnumType,
    int ByteCount,
    int? BitSize,
    int? ArrayLength,
    float Default,
    float Minimum,
    float Maximum,
    string DisplayName,
    string Description);

/// <summary>
/// A PARAMDEF as Bloodborne ships it in <c>paramdef/paramdef.paramdefbnd.dcx</c>
/// (format version 201: little-endian, 0xD0-byte fields; display names in UTF-16 or Shift-JIS by a header flag).
/// </summary>
public sealed class ParamDef
{
    public const short SupportedFormatVersion = 201;
    private const int FieldSize = 0xD0;

    private ParamDef(string paramType, int dataVersion, IReadOnlyList<ParamDefField> fields)
    {
        ParamType = paramType;
        DataVersion = dataVersion;
        Fields = fields;
    }

    /// <summary>The row structure name, matched by PARAM headers (<c>EQUIP_PARAM_GOODS_ST</c>).</summary>
    public string ParamType { get; }

    public int DataVersion { get; }

    public IReadOnlyList<ParamDefField> Fields { get; }

    public static ParamDef Read(ReadOnlySpan<byte> data)
    {
        if (data.Length < 0x38)
        {
            throw new GameFileFormatException("PARAMDEF too short.");
        }

        var dataVersion = BinaryPrimitives.ReadUInt16LittleEndian(data[0x06..]);
        var fieldCount = BinaryPrimitives.ReadUInt16LittleEndian(data[0x08..]);
        var fieldSize = BinaryPrimitives.ReadUInt16LittleEndian(data[0x0A..]);
        var paramType = BinaryText.FixedAscii(data.Slice(0x0C, 0x20));
        var bigEndian = data[0x2C] != 0;
        var unicode = data[0x2D] != 0;
        var formatVersion = BinaryPrimitives.ReadInt16LittleEndian(data[0x2E..]);
        if (bigEndian || formatVersion != SupportedFormatVersion || fieldSize != FieldSize)
        {
            throw new GameFileFormatException(
                $"PARAMDEF {paramType}: unsupported layout (format {formatVersion}, field size 0x{fieldSize:X}, " +
                $"big-endian {bigEndian}); Bloodborne uses little-endian format {SupportedFormatVersion}.");
        }

        var fieldsOffset = BinaryPrimitives.ReadInt64LittleEndian(data[0x30..]);
        if (fieldsOffset < 0x38 || fieldsOffset + ((long)fieldCount * FieldSize) > data.Length)
        {
            throw new GameFileFormatException($"PARAMDEF {paramType}: fields lie outside the file.");
        }

        var fields = new ParamDefField[fieldCount];
        for (var i = 0; i < fieldCount; i++)
        {
            fields[i] = ReadField(data, data.Slice((int)fieldsOffset + (i * FieldSize), FieldSize), paramType, unicode);
        }

        return new ParamDef(paramType, dataVersion, fields);
    }

    private static ParamDefField ReadField(ReadOnlySpan<byte> file, ReadOnlySpan<byte> field, string paramType, bool unicode)
    {
        var displayName = unicode ? BinaryText.FixedUtf16(field[..0x40]) : BinaryText.FixedAscii(field[..0x40]);
        var storageType = BinaryText.FixedAscii(field.Slice(0x40, 8));
        var defaultValue = BinaryPrimitives.ReadSingleLittleEndian(field[0x50..]);
        var minimum = BinaryPrimitives.ReadSingleLittleEndian(field[0x54..]);
        var maximum = BinaryPrimitives.ReadSingleLittleEndian(field[0x58..]);
        var byteCount = BinaryPrimitives.ReadInt32LittleEndian(field[0x64..]);
        var descriptionOffset = BinaryPrimitives.ReadInt64LittleEndian(field[0x68..]);
        var enumType = BinaryText.FixedAscii(field.Slice(0x70, 0x20));
        var internalName = BinaryText.FixedAscii(field.Slice(0x90, 0x20));
        var description = descriptionOffset <= 0 ? string.Empty
            : unicode ? BinaryText.NullTerminatedUtf16(file, descriptionOffset)
            : BinaryText.NullTerminatedShiftJis(file, descriptionOffset);

        var (name, bitSize, arrayLength) = ParseInternalName(internalName, paramType);
        if (byteCount <= 0)
        {
            throw new GameFileFormatException($"PARAMDEF {paramType}.{name}: byte count {byteCount}.");
        }

        return new ParamDefField(
            name, storageType, enumType, byteCount, bitSize, arrayLength,
            defaultValue, minimum, maximum, displayName, description);
    }

    /// <summary>
    /// <c>flag:1</c> is a 1-bit field, <c>pad[2]</c> a 2-element array. Some of the game's definitions space
    /// them out (<c>hasTarget : 1</c>).
    /// </summary>
    internal static (string Name, int? BitSize, int? ArrayLength) ParseInternalName(string internalName, string paramType)
    {
        var text = internalName.Trim();
        var colon = text.IndexOf(':', StringComparison.Ordinal);
        if (colon >= 0)
        {
            if (!int.TryParse(text.AsSpan(colon + 1).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var bits) || bits <= 0)
            {
                throw new GameFileFormatException($"PARAMDEF {paramType}: bad bit size in \"{internalName}\".");
            }

            return (text[..colon].TrimEnd(), bits, null);
        }

        var bracket = text.IndexOf('[', StringComparison.Ordinal);
        if (bracket >= 0 && text.EndsWith(']'))
        {
            var length = text.AsSpan(bracket + 1, text.Length - bracket - 2).Trim();
            if (!int.TryParse(length, NumberStyles.None, CultureInfo.InvariantCulture, out var count) || count <= 0)
            {
                throw new GameFileFormatException($"PARAMDEF {paramType}: bad array length in \"{internalName}\".");
            }

            return (text[..bracket].TrimEnd(), null, count);
        }

        return (text, null, null);
    }
}
