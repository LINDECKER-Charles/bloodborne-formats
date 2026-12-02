using System.Text;

namespace Bloodborne.Formats;

/// <summary>Fixed-size and null-terminated strings as FromSoftware files store them.</summary>
internal static class BinaryText
{
    private static readonly Encoding ShiftJis = CreateShiftJis();

    /// <summary>ASCII/Shift-JIS string in a fixed-size, zero-padded field.</summary>
    public static string FixedAscii(ReadOnlySpan<byte> field)
    {
        var end = field.IndexOf((byte)0);
        return ShiftJis.GetString(end < 0 ? field : field[..end]);
    }

    /// <summary>UTF-16LE string in a fixed-size, zero-padded field.</summary>
    public static string FixedUtf16(ReadOnlySpan<byte> field)
    {
        var length = Utf16Length(field);
        return Encoding.Unicode.GetString(field[..length]);
    }

    /// <summary>UTF-16LE string starting at <paramref name="offset"/>, up to a 16-bit null.</summary>
    public static string NullTerminatedUtf16(ReadOnlySpan<byte> data, long offset)
    {
        if (offset < 0 || offset >= data.Length)
        {
            throw new GameFileFormatException($"String offset 0x{offset:X} is outside the file (0x{data.Length:X} bytes).");
        }

        var tail = data[(int)offset..];
        return Encoding.Unicode.GetString(tail[..Utf16Length(tail)]);
    }

    /// <summary>Shift-JIS string starting at <paramref name="offset"/>, up to a null byte.</summary>
    public static string NullTerminatedShiftJis(ReadOnlySpan<byte> data, long offset)
    {
        if (offset < 0 || offset >= data.Length)
        {
            throw new GameFileFormatException($"String offset 0x{offset:X} is outside the file (0x{data.Length:X} bytes).");
        }

        return FixedAscii(data[(int)offset..]);
    }

    /// <summary>The Shift-JIS bytes of <paramref name="text"/> (no terminator).</summary>
    public static byte[] ShiftJisBytes(string text) => ShiftJis.GetBytes(text);

    private static int Utf16Length(ReadOnlySpan<byte> data)
    {
        for (var i = 0; i + 1 < data.Length; i += 2)
        {
            if (data[i] == 0 && data[i + 1] == 0)
            {
                return i;
            }
        }

        return data.Length & ~1;
    }

    private static Encoding CreateShiftJis()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(932);
    }
}
