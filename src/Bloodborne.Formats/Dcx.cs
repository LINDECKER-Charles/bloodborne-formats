using System.Buffers.Binary;
using System.IO.Compression;

namespace Bloodborne.Formats;

/// <summary>
/// A DCX container with DFLT (zlib) compression, the only kind Bloodborne uses
/// (header DFLT_10000_44_9: 0x4C bytes, then one zlib stream).
/// </summary>
/// <param name="Header">The original 0x4C-byte header, reused when the container is written again.</param>
/// <param name="Body">The decompressed payload.</param>
public sealed record DcxFile(byte[] Header, byte[] Body);

public static class Dcx
{
    public const int HeaderSize = 0x4C;
    private const int UncompressedSizeOffset = 0x1C;
    private const int CompressedSizeOffset = 0x20;

    public static DcxFile Decompress(ReadOnlySpan<byte> file)
    {
        if (file.Length < HeaderSize)
        {
            throw new GameFileFormatException($"DCX file too short ({file.Length} bytes).");
        }

        ExpectMagic(file, 0x00, "DCX\0");
        ExpectMagic(file, 0x18, "DCS\0");
        ExpectMagic(file, 0x24, "DCP\0");
        ExpectMagic(file, 0x28, "DFLT");
        ExpectMagic(file, 0x44, "DCA\0");

        var uncompressedSize = BinaryPrimitives.ReadUInt32BigEndian(file[UncompressedSizeOffset..]);
        var compressedSize = BinaryPrimitives.ReadUInt32BigEndian(file[CompressedSizeOffset..]);
        if (compressedSize > file.Length - HeaderSize)
        {
            throw new GameFileFormatException(
                $"DCX declares {compressedSize} compressed bytes, the file holds {file.Length - HeaderSize}.");
        }

        var body = new byte[uncompressedSize];
        using (var input = new MemoryStream(file.Slice(HeaderSize, (int)compressedSize).ToArray(), writable: false))
        using (var zlib = new ZLibStream(input, CompressionMode.Decompress))
        {
            zlib.ReadExactly(body);
            if (zlib.ReadByte() != -1)
            {
                throw new GameFileFormatException($"DCX payload is larger than its declared {uncompressedSize} bytes.");
            }
        }

        return new DcxFile(file[..HeaderSize].ToArray(), body);
    }

    /// <summary>The container with <paramref name="body"/> compressed under <paramref name="header"/>, sizes updated.</summary>
    public static byte[] Compress(ReadOnlySpan<byte> header, ReadOnlySpan<byte> body)
    {
        if (header.Length != HeaderSize)
        {
            throw new ArgumentException($"A DCX header is {HeaderSize} bytes.", nameof(header));
        }

        using var output = new MemoryStream();
        output.Write(header);
        using (var zlib = new ZLibStream(output, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            zlib.Write(body);
        }

        var file = output.ToArray();
        BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(UncompressedSizeOffset), checked((uint)body.Length));
        BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(CompressedSizeOffset), checked((uint)(file.Length - HeaderSize)));
        return file;
    }

    private static void ExpectMagic(ReadOnlySpan<byte> file, int offset, string magic)
    {
        for (var i = 0; i < magic.Length; i++)
        {
            if (file[offset + i] != magic[i])
            {
                throw new GameFileFormatException(
                    $"Not a DFLT DCX file: expected \"{magic.TrimEnd('\0')}\" at 0x{offset:X}.");
            }
        }
    }
}
