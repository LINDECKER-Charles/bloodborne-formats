using System.Buffers.Binary;
using System.Text;

namespace Bloodborne.Formats;

/// <summary>One texture of a PS4 TPF: its description and its data as stored (tiled, see <see cref="Ps4Tiling"/>).</summary>
public sealed class TpfTexture
{
    public required string Name { get; set; }

    /// <summary>FromSoftware's format code (102 for BC7).</summary>
    public byte Format { get; set; }

    public byte Type { get; set; }

    public byte Mipmaps { get; set; }

    public byte Flags { get; set; }

    public short Width { get; set; }

    public short Height { get; set; }

    /// <summary>1 for a flat texture, 6 for a cube.</summary>
    public int TextureCount { get; set; }

    public int Unknown { get; set; }

    /// <summary>The DXGI format the code above maps to (98 for BC7_UNORM).</summary>
    public int DxgiFormat { get; set; }

    public required byte[] Data { get; set; }
}

/// <summary>
/// TPF texture packs in their PS4 form (platform 4): a 0x10 header, one 0x24 entry per texture, the names, then each
/// texture's data aligned on 0x10. Textures with a float block are not supported.
/// </summary>
public sealed class Tpf
{
    private const int HeaderSize = 0x10;
    private const int EntrySize = 0x24;
    private const int DataAlignment = 0x10;
    private const byte Ps4 = 4;
    private const byte Utf16Names = 1;
    private static readonly byte[] Magic = "TPF\0"u8.ToArray();

    private Tpf(byte flag, byte encoding, List<TpfTexture> textures)
    {
        Flag = flag;
        Encoding = encoding;
        Textures = textures;
    }

    public byte Flag { get; }

    /// <summary>1: UTF-16 names; otherwise Shift-JIS.</summary>
    public byte Encoding { get; }

    public List<TpfTexture> Textures { get; }

    public static Tpf Read(ReadOnlySpan<byte> data)
    {
        if (data.Length < HeaderSize || !data[..4].SequenceEqual(Magic) || data[0x0C] != Ps4 || data[0x0F] != 0)
        {
            throw new GameFileFormatException("Not a PS4 TPF.");
        }

        var count = BinaryPrimitives.ReadInt32LittleEndian(data[0x08..]);
        if (count < 0 || HeaderSize + ((long)count * EntrySize) > data.Length)
        {
            throw new GameFileFormatException("TPF entries lie outside the file.");
        }

        var encoding = data[0x0E];
        var textures = new List<TpfTexture>(count);
        for (var i = 0; i < count; i++)
        {
            var entry = data.Slice(HeaderSize + (i * EntrySize), EntrySize);
            var offset = BinaryPrimitives.ReadInt32LittleEndian(entry);
            var size = BinaryPrimitives.ReadInt32LittleEndian(entry[4..]);
            var nameOffset = BinaryPrimitives.ReadInt32LittleEndian(entry[0x18..]);
            if (BinaryPrimitives.ReadInt32LittleEndian(entry[0x1C..]) != 0)
            {
                throw new GameFileFormatException($"TPF texture {i} has a float block: not supported.");
            }

            if (offset < 0 || size < 0 || (long)offset + size > data.Length || nameOffset < 0 || nameOffset >= data.Length)
            {
                throw new GameFileFormatException($"TPF texture {i} lies outside the file.");
            }

            textures.Add(new TpfTexture
            {
                Name = ReadName(data, nameOffset, encoding),
                Format = entry[8],
                Type = entry[9],
                Mipmaps = entry[10],
                Flags = entry[11],
                Width = BinaryPrimitives.ReadInt16LittleEndian(entry[12..]),
                Height = BinaryPrimitives.ReadInt16LittleEndian(entry[14..]),
                TextureCount = BinaryPrimitives.ReadInt32LittleEndian(entry[0x10..]),
                Unknown = BinaryPrimitives.ReadInt32LittleEndian(entry[0x14..]),
                DxgiFormat = BinaryPrimitives.ReadInt32LittleEndian(entry[0x20..]),
                Data = data.Slice(offset, size).ToArray(),
            });
        }

        return new Tpf(data[0x0D], encoding, textures);
    }

    public byte[] Write()
    {
        var names = Textures.Select(t => EncodeName(t.Name, Encoding)).ToList();
        var namesStart = HeaderSize + (Textures.Count * EntrySize);
        var position = namesStart + names.Sum(n => n.Length);
        var offsets = new int[Textures.Count];
        for (var i = 0; i < Textures.Count; i++)
        {
            position = Align(position);
            offsets[i] = position;
            position += Textures[i].Data.Length;
        }

        var result = new byte[position];
        Magic.CopyTo(result, 0);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(0x04), Textures.Sum(t => t.Data.Length));
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(0x08), Textures.Count);
        result[0x0C] = Ps4;
        result[0x0D] = Flag;
        result[0x0E] = Encoding;

        var nameOffset = namesStart;
        for (var i = 0; i < Textures.Count; i++)
        {
            var texture = Textures[i];
            var entry = result.AsSpan(HeaderSize + (i * EntrySize), EntrySize);
            BinaryPrimitives.WriteInt32LittleEndian(entry, offsets[i]);
            BinaryPrimitives.WriteInt32LittleEndian(entry[4..], texture.Data.Length);
            entry[8] = texture.Format;
            entry[9] = texture.Type;
            entry[10] = texture.Mipmaps;
            entry[11] = texture.Flags;
            BinaryPrimitives.WriteInt16LittleEndian(entry[12..], texture.Width);
            BinaryPrimitives.WriteInt16LittleEndian(entry[14..], texture.Height);
            BinaryPrimitives.WriteInt32LittleEndian(entry[0x10..], texture.TextureCount);
            BinaryPrimitives.WriteInt32LittleEndian(entry[0x14..], texture.Unknown);
            BinaryPrimitives.WriteInt32LittleEndian(entry[0x18..], nameOffset);
            BinaryPrimitives.WriteInt32LittleEndian(entry[0x20..], texture.DxgiFormat);
            names[i].CopyTo(result, nameOffset);
            nameOffset += names[i].Length;
            texture.Data.CopyTo(result, offsets[i]);
        }

        return result;
    }

    private static int Align(int position) => (position + DataAlignment - 1) / DataAlignment * DataAlignment;

    private static string ReadName(ReadOnlySpan<byte> data, int offset, byte encoding)
    {
        var rest = data[offset..];
        if (encoding == Utf16Names)
        {
            for (var i = 0; i + 1 < rest.Length; i += 2)
            {
                if (rest[i] == 0 && rest[i + 1] == 0)
                {
                    return System.Text.Encoding.Unicode.GetString(rest[..i]);
                }
            }
        }
        else if (rest.IndexOf((byte)0) >= 0)
        {
            return BinaryText.NullTerminatedShiftJis(data, offset);
        }

        throw new GameFileFormatException($"TPF name at 0x{offset:X} has no terminator.");
    }

    private static byte[] EncodeName(string name, byte encoding) => encoding == Utf16Names
        ? [.. System.Text.Encoding.Unicode.GetBytes(name), 0, 0]
        : [.. BinaryText.ShiftJisBytes(name), 0];
}
