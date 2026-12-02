using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace Bloodborne.Formats;

/// <summary>Comparison operators of ESD expressions, as their opcode.</summary>
public enum EsdComparison : byte
{
    LessOrEqual = 0x91,
    GreaterOrEqual = 0x92,
    Less = 0x93,
    Greater = 0x94,
    Equal = 0x95,
    NotEqual = 0x96,
}

/// <summary>
/// Builds ESD expressions (condition evaluators, command arguments): postfix bytecode ending with <see cref="End"/>.
/// An integer in -64..63 is the single byte <c>0x40 + v</c>, any other is <c>0x82</c> + int32; <c>0x80</c> + float32;
/// <c>0x81</c> + float64; <c>0xA5</c> + null-terminated UTF-16 string; a call pushes the function id, then its
/// arguments, then <c>0x84 + n</c>.
/// </summary>
public static class EsdBytecode
{
    public const byte End = 0xA1;

    /// <summary>The highest argument count the game's scripts pass to a function (<c>0x89</c>).</summary>
    public const int MaxCallArguments = 5;

    private const byte Float32 = 0x80;
    private const byte Float64 = 0x81;
    private const byte Integer = 0x82;
    private const byte Call0 = 0x84;
    private const byte Utf16 = 0xA5;
    private const byte MachineArgument = 0xB8;

    private static readonly byte[] ConstantTrue = [0x41, End];

    /// <summary>The evaluator that always holds (<c>41 A1</c>, the constant 1).</summary>
    public static ReadOnlyMemory<byte> True => ConstantTrue;

    /// <summary>The constant <paramref name="value"/>: a command argument, or an evaluator.</summary>
    public static ReadOnlyMemory<byte> IntConstant(int value)
    {
        var bytes = new List<byte>(6);
        PushInt(bytes, value);
        bytes.Add(End);
        return bytes.ToArray();
    }

    public static ReadOnlyMemory<byte> FloatConstant(float value)
    {
        var bytes = new byte[6];
        bytes[0] = Float32;
        BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(1), value);
        bytes[5] = End;
        return bytes;
    }

    public static ReadOnlyMemory<byte> TextConstant(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        byte[] bytes = [Utf16, .. Encoding.Unicode.GetBytes(value + "\0"), End];
        return bytes;
    }

    /// <summary><c>f<paramref name="function"/>(arguments) == value</c>, e.g. <c>f15(flag) == 1</c> for "event flag is set".</summary>
    public static ReadOnlyMemory<byte> CallEquals(int function, ReadOnlySpan<int> arguments, int value) =>
        CallCompare(function, arguments, EsdComparison.Equal, value);

    /// <summary>
    /// <c>f<paramref name="function"/>(arguments) op value</c>. Written as the shorter of the two forms the game uses:
    /// most of its scripts put a <c>0xA6</c> right after the call, whose effect is not established.
    /// </summary>
    public static ReadOnlyMemory<byte> CallCompare(int function, ReadOnlySpan<int> arguments, EsdComparison comparison, int value)
    {
        if (arguments.Length > MaxCallArguments)
        {
            throw new ArgumentOutOfRangeException(nameof(arguments), arguments.Length, $"At most {MaxCallArguments} arguments.");
        }

        if (!Enum.IsDefined(comparison))
        {
            throw new ArgumentOutOfRangeException(nameof(comparison), comparison, null);
        }

        var bytes = new List<byte>();
        PushInt(bytes, function);
        foreach (var argument in arguments)
        {
            PushInt(bytes, argument);
        }

        bytes.Add((byte)(Call0 + arguments.Length));
        PushInt(bytes, value);
        bytes.Add((byte)comparison);
        bytes.Add(End);
        return bytes.ToArray();
    }

    /// <summary>
    /// The indexes of the machine arguments the bytecode reads (<c>k B8</c>). An index the bytecode computes instead of
    /// pushing as a constant is reported as -1.
    /// </summary>
    public static IReadOnlySet<int> ArgumentsRead(ReadOnlyMemory<byte> bytecode)
    {
        var bytes = bytecode.Span;
        var read = new HashSet<int>();
        int? last = null;
        var at = 0;
        while (at < bytes.Length)
        {
            var op = bytes[at++];
            int? pushed = null;
            switch (op)
            {
                case < 0x80:
                    pushed = op - 0x40;
                    break;
                case Integer when at + 4 <= bytes.Length:
                    pushed = BinaryPrimitives.ReadInt32LittleEndian(bytes[at..]);
                    at += 4;
                    break;
                case Integer or Float32:
                    at += 4;
                    break;
                case Float64:
                    at += 8;
                    break;
                case Utf16:
                    while (at + 1 < bytes.Length && (bytes[at] != 0 || bytes[at + 1] != 0))
                    {
                        at += 2;
                    }

                    at += 2;
                    break;
                case MachineArgument:
                    read.Add(last ?? -1);
                    break;
            }

            last = pushed;
        }

        return read;
    }

    /// <summary>
    /// A readable form for messages: constants, <c>call/n</c>, comparisons and <c>&amp;&amp;</c>/<c>||</c> by name, any
    /// other opcode as <c>op:XX</c>.
    /// </summary>
    public static string Disassemble(ReadOnlyMemory<byte> bytecode)
    {
        var bytes = bytecode.Span;
        var tokens = new List<string>();
        var at = 0;
        while (at < bytes.Length)
        {
            var op = bytes[at++];
            var operandSize = op switch { Float32 or Integer => 4, Float64 => 8, _ => 0 };
            if (at + operandSize > bytes.Length)
            {
                tokens.Add($"op:{op:X2} <truncated>");
                break;
            }

            string token;
            switch (op)
            {
                case < 0x80:
                    token = (op - 0x40).ToString(CultureInfo.InvariantCulture);
                    break;
                case Float32:
                    token = BinaryPrimitives.ReadSingleLittleEndian(bytes[at..]).ToString("R", CultureInfo.InvariantCulture) + "f";
                    at += 4;
                    break;
                case Float64:
                    token = BinaryPrimitives.ReadDoubleLittleEndian(bytes[at..]).ToString("R", CultureInfo.InvariantCulture);
                    at += 8;
                    break;
                case Integer:
                    token = BinaryPrimitives.ReadInt32LittleEndian(bytes[at..]).ToString(CultureInfo.InvariantCulture);
                    at += 4;
                    break;
                case Utf16:
                    var end = at;
                    while (end + 1 < bytes.Length && (bytes[end] != 0 || bytes[end + 1] != 0))
                    {
                        end += 2;
                    }

                    if (end + 1 >= bytes.Length)
                    {
                        token = "<truncated>";
                        at = bytes.Length;
                        break;
                    }

                    token = $"\"{Encoding.Unicode.GetString(bytes[at..end])}\"";
                    at = end + 2;
                    break;
                case >= Call0 and <= Call0 + 6:
                    token = $"call/{op - Call0}";
                    break;
                case 0x98:
                    token = "&&";
                    break;
                case 0x99:
                    token = "||";
                    break;
                case End:
                    token = "end";
                    break;
                case 0x8C:
                    token = "+";
                    break;
                case 0x8F:
                    token = "*";
                    break;
                case 0xA6:
                    token = "a6";
                    break;
                case 0xB7:
                    token = "b7";
                    break;
                case 0xB8:
                    token = "arg";
                    break;
                case 0xB9:
                    token = "result";
                    break;
                case 0xBA:
                    token = "running";
                    break;
                default:
                    token = Enum.IsDefined((EsdComparison)op) ? Operator((EsdComparison)op) : $"op:{op:X2}";
                    break;
            }

            tokens.Add(token);
        }

        return string.Join(' ', tokens);
    }

    private static string Operator(EsdComparison comparison) => comparison switch
    {
        EsdComparison.LessOrEqual => "<=",
        EsdComparison.GreaterOrEqual => ">=",
        EsdComparison.Less => "<",
        EsdComparison.Greater => ">",
        EsdComparison.Equal => "==",
        _ => "!=",
    };

    internal static void PushInt(List<byte> bytes, int value)
    {
        if (value is >= -0x40 and < 0x40)
        {
            bytes.Add((byte)(value + 0x40));
            return;
        }

        bytes.Add(Integer);
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(buffer, value);
        bytes.AddRange(buffer);
    }
}
