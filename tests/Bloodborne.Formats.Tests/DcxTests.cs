using System.Buffers.Binary;
using System.Text;

namespace Bloodborne.Formats.Tests;

public class DcxTests
{
    [Fact]
    public void Compress_then_decompress_returns_the_body_and_keeps_the_header()
    {
        var header = DfltHeader();
        var body = Enumerable.Range(0, 100_000).Select(i => (byte)(i * 31 % 251)).ToArray();

        var file = Dcx.Compress(header, body);
        var read = Dcx.Decompress(file);

        Assert.Equal(body, read.Body);
        Assert.Equal((uint)body.Length, BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(0x1C)));
        Assert.Equal((uint)(file.Length - Dcx.HeaderSize), BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(0x20)));
        Assert.Equal(header.AsSpan(0, 0x1C).ToArray(), read.Header.AsSpan(0, 0x1C).ToArray());
        Assert.Equal(header.AsSpan(0x24).ToArray(), read.Header.AsSpan(0x24).ToArray());
    }

    [Fact]
    public void Decompress_rejects_a_file_that_is_not_dflt_dcx()
    {
        var file = DfltHeader();
        Encoding.ASCII.GetBytes("EDGE").CopyTo(file, 0x28);

        Assert.Throws<GameFileFormatException>(() => Dcx.Decompress(file));
    }

    [Fact]
    public void Decompress_rejects_a_declared_size_larger_than_the_file()
    {
        var file = Dcx.Compress(DfltHeader(), new byte[64]);
        BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(0x20), (uint)file.Length);

        Assert.Throws<GameFileFormatException>(() => Dcx.Decompress(file));
    }

    /// <summary>The header Bloodborne's DCX files start with (DFLT_10000_44_9), sizes zeroed.</summary>
    private static byte[] DfltHeader()
    {
        var header = new byte[Dcx.HeaderSize];
        void Ascii(int offset, string text) => Encoding.ASCII.GetBytes(text).CopyTo(header, offset);
        void Int(int offset, uint value) => BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(offset), value);
        Ascii(0x00, "DCX\0");
        Int(0x04, 0x10000);
        Int(0x08, 0x18);
        Int(0x0C, 0x24);
        Int(0x10, 0x44);
        Int(0x14, 0x4C);
        Ascii(0x18, "DCS\0");
        Ascii(0x24, "DCP\0");
        Ascii(0x28, "DFLT");
        Int(0x2C, 0x20);
        header[0x30] = 9;
        Int(0x40, 0x00010100);
        Ascii(0x44, "DCA\0");
        Int(0x48, 8);
        return header;
    }
}
