using System.Buffers.Binary;

namespace Bloodborne.Formats;

/// <summary>One file of a BND4 archive.</summary>
/// <param name="Id">The binder ID (FMG id in msgbnd archives).</param>
/// <param name="Path">The full internal path, as stored.</param>
/// <param name="Offset">Data offset in the archive.</param>
/// <param name="Size">Data size in bytes.</param>
public sealed record Bnd4Entry(int Id, string Path, int Offset, int Size)
{
    /// <summary>The file name without its internal folders.</summary>
    public string Name => Path[(Path.LastIndexOfAny(['\\', '/']) + 1)..];
}

/// <summary>
/// A BND4 archive in Bloodborne's layout (format 0x74: IDs, names, 32-bit offsets, uncompressed files,
/// 0x24-byte file headers). Files are exposed as slices of <see cref="Data"/>: changing a file in place,
/// without changing its size, changes the archive.
/// </summary>
public sealed class Bnd4Archive
{
    private const int FileHeaderSize = 0x24;
    private const byte SupportedFormat = 0x74;
    private const int DataAlignment = 16;

    private Bnd4Archive(byte[] data, IReadOnlyList<Bnd4Entry> entries)
    {
        Data = data;
        Entries = entries;
    }

    public byte[] Data { get; }

    public IReadOnlyList<Bnd4Entry> Entries { get; }

    public static Bnd4Archive Read(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        ReadOnlySpan<byte> span = data;
        if (span.Length < 0x40 || !span[..4].SequenceEqual("BND4"u8))
        {
            throw new GameFileFormatException("Not a BND4 archive.");
        }

        if (span[0x09] != 0)
        {
            throw new GameFileFormatException("Big-endian BND4 archives are not supported.");
        }

        var count = BinaryPrimitives.ReadInt32LittleEndian(span[0x0C..]);
        var headerSize = BinaryPrimitives.ReadInt64LittleEndian(span[0x10..]);
        var fileHeaderSize = BinaryPrimitives.ReadInt64LittleEndian(span[0x20..]);
        var unicode = span[0x30] != 0;
        var format = span[0x31];
        if (headerSize != 0x40 || fileHeaderSize != FileHeaderSize || format != SupportedFormat)
        {
            throw new GameFileFormatException(
                $"Unsupported BND4 layout (header 0x{headerSize:X}, file header 0x{fileHeaderSize:X}, format 0x{format:X2}).");
        }

        if (count < 0 || 0x40L + ((long)count * FileHeaderSize) > span.Length)
        {
            throw new GameFileFormatException($"BND4 file count {count} does not fit the archive.");
        }

        var entries = new Bnd4Entry[count];
        for (var i = 0; i < count; i++)
        {
            var header = span.Slice(0x40 + (i * FileHeaderSize), FileHeaderSize);
            var compressedSize = BinaryPrimitives.ReadInt64LittleEndian(header[0x08..]);
            var uncompressedSize = BinaryPrimitives.ReadInt64LittleEndian(header[0x10..]);
            var offset = BinaryPrimitives.ReadUInt32LittleEndian(header[0x18..]);
            var id = BinaryPrimitives.ReadInt32LittleEndian(header[0x1C..]);
            var nameOffset = BinaryPrimitives.ReadUInt32LittleEndian(header[0x20..]);
            if (compressedSize != uncompressedSize)
            {
                throw new GameFileFormatException($"BND4 file {id} is compressed inside the archive: not supported.");
            }

            if (offset + uncompressedSize > span.Length)
            {
                throw new GameFileFormatException($"BND4 file {id} lies outside the archive.");
            }

            var path = unicode
                ? BinaryText.NullTerminatedUtf16(span, nameOffset)
                : BinaryText.NullTerminatedShiftJis(span, nameOffset);
            entries[i] = new Bnd4Entry(id, path, (int)offset, (int)uncompressedSize);
        }

        return new Bnd4Archive(data, entries);
    }

    /// <summary>The entry whose file name (without folders) is <paramref name="fileName"/>, case-insensitively.</summary>
    public Bnd4Entry Find(string fileName)
    {
        var matches = Entries.Where(e => string.Equals(e.Name, fileName, StringComparison.OrdinalIgnoreCase)).ToList();
        return matches.Count switch
        {
            1 => matches[0],
            0 => throw new GameFileFormatException($"\"{fileName}\" is not in the archive."),
            _ => throw new GameFileFormatException($"\"{fileName}\" is in the archive {matches.Count} times."),
        };
    }

    public Bnd4Entry FindById(int id) =>
        Entries.SingleOrDefault(e => e.Id == id)
        ?? throw new GameFileFormatException($"No file with ID {id} in the archive.");

    /// <summary>
    /// A new archive where the files of <paramref name="replacements"/> (keyed by ID) hold new contents, of any size.
    /// Header, file headers and names are kept; file data is laid out again in entry order, each file at a 16-byte
    /// boundary (zero padding) and nothing after the last one, as the game's archives are.
    /// </summary>
    public byte[] Rebuild(IReadOnlyDictionary<int, byte[]> replacements)
    {
        ArgumentNullException.ThrowIfNull(replacements);
        foreach (var id in replacements.Keys)
        {
            if (!Entries.Any(e => e.Id == id))
            {
                throw new ArgumentException($"No file with ID {id} in the archive.", nameof(replacements));
            }
        }

        if (Entries.Count == 0)
        {
            return [.. Data];
        }

        var dataStart = Entries.Min(e => e.Offset);
        using var output = new MemoryStream();
        output.Write(Data, 0, dataStart);
        var layout = new (long Offset, int Size)[Entries.Count];
        for (var i = 0; i < Entries.Count; i++)
        {
            var entry = Entries[i];
            ReadOnlySpan<byte> content = replacements.TryGetValue(entry.Id, out var replacement)
                ? replacement ?? throw new ArgumentException($"Null contents for file {entry.Id}.", nameof(replacements))
                : Data.AsSpan(entry.Offset, entry.Size);
            output.Write(new byte[(int)(-output.Length & (DataAlignment - 1))]);
            layout[i] = (output.Length, content.Length);
            output.Write(content);
        }

        var archive = output.ToArray();
        for (var i = 0; i < Entries.Count; i++)
        {
            var header = archive.AsSpan(0x40 + (i * FileHeaderSize), FileHeaderSize);
            BinaryPrimitives.WriteInt64LittleEndian(header[0x08..], layout[i].Size);
            BinaryPrimitives.WriteInt64LittleEndian(header[0x10..], layout[i].Size);
            BinaryPrimitives.WriteUInt32LittleEndian(header[0x18..], checked((uint)layout[i].Offset));
        }

        return archive;
    }

    /// <summary>The file's bytes, a writable view on <see cref="Data"/>.</summary>
    public Memory<byte> Open(Bnd4Entry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return Data.AsMemory(entry.Offset, entry.Size);
    }
}
