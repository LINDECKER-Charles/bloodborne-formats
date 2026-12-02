namespace Bloodborne.Formats;

/// <summary>
/// An ESD expression written only in shapes the game's own talk scripts use, so that a new evaluator or argument
/// reads like one the game already runs:
/// <list type="bullet">
/// <item>every call is followed by <c>0xA6</c>, as 10 951 calls of the game are;</item>
/// <item>a conjunction is <c>a A6 b &amp;&amp; A6 c &amp;&amp; …</c>, the lamps' own talk check;</item>
/// <item>a disjunction is <c>a b ||</c>;</item>
/// <item>a sum is a constant, then <c>arg * k</c> terms each followed by <c>+</c> (<c>0x8C</c>), as the lamps compute
/// their flags: the game never adds a bare argument;</item>
/// <item>"the called machine has returned" is <c>B9 BA !=</c>.</item>
/// </list>
/// A call takes constants and machine arguments only: no script of the game nests a call in another call's arguments.
/// </summary>
public sealed class EsdExpression
{
    private const byte Plus = 0x8C;
    private const byte Times = 0x8F;
    private const byte And = 0x98;
    private const byte Or = 0x99;
    private const byte AfterCall = 0xA6;
    private const byte MachineArgument = 0xB8;
    private const byte CallResult = 0xB9;
    private const byte CallRunning = 0xBA;
    private const byte Call0 = 0x84;

    private readonly byte[] _code;

    private EsdExpression(byte[] code, bool hasCall)
    {
        _code = code;
        HasCall = hasCall;
    }

    /// <summary>The called machine has returned, whatever its result (the parent condition of the game's calls).</summary>
    public static EsdExpression CallFinished { get; } = new([CallResult, CallRunning, (byte)EsdComparison.NotEqual], hasCall: false);

    /// <summary>The expression holds a function call.</summary>
    public bool HasCall { get; }

    public static EsdExpression Constant(int value)
    {
        var bytes = new List<byte>(5);
        EsdBytecode.PushInt(bytes, value);
        return new EsdExpression([.. bytes], hasCall: false);
    }

    /// <summary>Argument <paramref name="index"/> of the machine the expression runs in (<c>index B8</c>).</summary>
    public static EsdExpression Argument(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        var bytes = new List<byte>(2);
        EsdBytecode.PushInt(bytes, index);
        bytes.Add(MachineArgument);
        return new EsdExpression([.. bytes], hasCall: false);
    }

    /// <summary><c>arg<paramref name="index"/> * <paramref name="factor"/></c>: a machine argument as a sum takes it.</summary>
    public static EsdExpression ArgumentTimes(int index, int factor)
    {
        var bytes = new List<byte>(Argument(index)._code);
        EsdBytecode.PushInt(bytes, factor);
        bytes.Add(Times);
        return new EsdExpression([.. bytes], hasCall: false);
    }

    /// <summary><c>constant + term1 + term2 …</c>, the constant first, as the game writes its sums.</summary>
    public static EsdExpression Sum(int constant, params ReadOnlySpan<EsdExpression> terms)
    {
        if (terms.IsEmpty)
        {
            throw new ArgumentException("At least one term.", nameof(terms));
        }

        var bytes = new List<byte>();
        EsdBytecode.PushInt(bytes, constant);
        foreach (var term in terms)
        {
            if (term.HasCall)
            {
                throw new ArgumentException("A sum term cannot hold a call.", nameof(terms));
            }

            bytes.AddRange(term._code);
            bytes.Add(Plus);
        }

        return new EsdExpression([.. bytes], hasCall: false);
    }

    /// <summary><c>f<paramref name="function"/>(arguments)</c>, followed by <c>0xA6</c>.</summary>
    public static EsdExpression Call(int function, params ReadOnlySpan<EsdExpression> arguments)
    {
        if (arguments.Length > EsdBytecode.MaxCallArguments)
        {
            throw new ArgumentOutOfRangeException(nameof(arguments), arguments.Length, $"At most {EsdBytecode.MaxCallArguments} arguments.");
        }

        var bytes = new List<byte>();
        EsdBytecode.PushInt(bytes, function);
        foreach (var argument in arguments)
        {
            if (argument.HasCall)
            {
                throw new ArgumentException("A call argument cannot hold a call: no script of the game does it.", nameof(arguments));
            }

            bytes.AddRange(argument._code);
        }

        bytes.Add((byte)(Call0 + arguments.Length));
        bytes.Add(AfterCall);
        return new EsdExpression([.. bytes], hasCall: true);
    }

    /// <summary><c>this op value</c>.</summary>
    public EsdExpression Is(EsdComparison comparison, int value)
    {
        if (!Enum.IsDefined(comparison))
        {
            throw new ArgumentOutOfRangeException(nameof(comparison), comparison, null);
        }

        var bytes = new List<byte>(_code);
        EsdBytecode.PushInt(bytes, value);
        bytes.Add((byte)comparison);
        return new EsdExpression([.. bytes], HasCall);
    }

    /// <summary>Every term holds: <c>t1 A6 t2 &amp;&amp; A6 t3 &amp;&amp; …</c>. One term is returned as it is.</summary>
    public static EsdExpression All(params ReadOnlySpan<EsdExpression> terms)
    {
        if (terms.IsEmpty)
        {
            throw new ArgumentException("At least one term.", nameof(terms));
        }

        var bytes = new List<byte>(terms[0]._code);
        for (var i = 1; i < terms.Length; i++)
        {
            bytes.Add(AfterCall);
            bytes.AddRange(terms[i]._code);
            bytes.Add(And);
        }

        return new EsdExpression([.. bytes], Any(terms, t => t.HasCall));
    }

    /// <summary>At least one term holds: <c>t1 t2 || t3 || …</c>.</summary>
    public static EsdExpression AnyOf(params ReadOnlySpan<EsdExpression> terms)
    {
        if (terms.IsEmpty)
        {
            throw new ArgumentException("At least one term.", nameof(terms));
        }

        var bytes = new List<byte>(terms[0]._code);
        for (var i = 1; i < terms.Length; i++)
        {
            bytes.AddRange(terms[i]._code);
            bytes.Add(Or);
        }

        return new EsdExpression([.. bytes], Any(terms, t => t.HasCall));
    }

    /// <summary>The bytecode, ended by <c>0xA1</c>: an evaluator or a command argument.</summary>
    public ReadOnlyMemory<byte> ToBytecode() => (byte[])[.. _code, EsdBytecode.End];

    public override string ToString() => EsdBytecode.Disassemble(ToBytecode());

    private static bool Any(ReadOnlySpan<EsdExpression> terms, Func<EsdExpression, bool> predicate)
    {
        foreach (var term in terms)
        {
            if (predicate(term))
            {
                return true;
            }
        }

        return false;
    }
}
