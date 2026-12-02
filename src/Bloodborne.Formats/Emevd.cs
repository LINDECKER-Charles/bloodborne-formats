using System.Buffers.Binary;

namespace Bloodborne.Formats;

/// <summary>An event instruction <c>bank:id</c> with its packed arguments (little-endian, 4-byte aligned).</summary>
public sealed record EmevdInstruction(int Bank, int Id, ReadOnlyMemory<byte> Arguments)
{
    public EmevdInstruction(int bank, int id)
        : this(bank, id, ReadOnlyMemory<byte>.Empty)
    {
    }

    public bool Is(int bank, int id) => Bank == bank && Id == id;

    /// <summary>Same instruction and same argument bytes (record equality compares the buffers, not their content).</summary>
    public bool SameAs(EmevdInstruction other) =>
        Bank == other.Bank && Id == other.Id && Arguments.Span.SequenceEqual(other.Arguments.Span);

    public override string ToString() => $"{Bank}:{Id} [{Convert.ToHexStringLower(Arguments.Span)}]";
}

/// <summary>Copies bytes of the arguments an event is started with (2000:0) into one of its instructions.</summary>
public sealed record EmevdParameter(long InstructionIndex, long TargetStartByte, long SourceStartByte, int ByteCount, int Unknown);

/// <summary>An event script: instructions run in order when the event starts.</summary>
public sealed class EmevdEvent(long id, uint restBehavior, IEnumerable<EmevdInstruction> instructions, IEnumerable<EmevdParameter>? parameters = null)
{
    public long Id { get; } = id;

    /// <summary>What resting at a lamp does to the event (0: nothing, 1: restart, 2: end).</summary>
    public uint RestBehavior { get; } = restBehavior;

    public List<EmevdInstruction> Instructions { get; } = [.. instructions];

    public List<EmevdParameter> Parameters { get; } = [.. parameters ?? []];
}

/// <summary>
/// An event file (<c>event/*.emevd</c>, decompressed), 64-bit little-endian as Bloodborne ships it. Every table is
/// rebuilt on write, so events and instructions can be added. <see cref="Read"/> only accepts a file that
/// <see cref="Write"/> reproduces byte for byte (true of every file of the game): an edit never carries an
/// unknown layout along. Layers (instruction masks) are not supported; Bloodborne uses none.
/// </summary>
public sealed class Emevd
{
    private const int HeaderSize = 0x90;
    private const int SignatureSize = 0x0C;
    private const int EventSize = 0x30;
    private const int InstructionSize = 0x20;
    private const int ParameterSize = 0x20;

    /// <summary>The offset the game writes for an absent table entry (no parameters, no arguments, no layer).</summary>
    private const long None = 0xFFFFFFFF;

    private readonly byte[] _signature;

    private Emevd(byte[] signature, List<EmevdEvent> events, List<long> linkedFiles, byte[] strings)
    {
        _signature = signature;
        Events = events;
        LinkedFiles = linkedFiles;
        Strings = strings;
    }

    public List<EmevdEvent> Events { get; }

    /// <summary>Offsets in <see cref="Strings"/> of the event files this one links (kept as they are).</summary>
    public IReadOnlyList<long> LinkedFiles { get; }

    public ReadOnlyMemory<byte> Strings { get; }

    public EmevdEvent? Find(long id) => Events.SingleOrDefault(e => e.Id == id);

    public static Emevd Read(ReadOnlySpan<byte> data)
    {
        if (data.Length < HeaderSize || !data[..4].SequenceEqual("EVD\0"u8))
        {
            throw new GameFileFormatException("EMEVD : en-tête EVD absent.");
        }

        if (data[4] != 0 || data[5] != 0xFF)
        {
            throw new GameFileFormatException("EMEVD : seul le format 64 bits little-endian est pris en charge.");
        }

        var version = BinaryPrimitives.ReadInt32LittleEndian(data[8..]);
        if (version is not (0xCC or 0xCD) || BinaryPrimitives.ReadInt32LittleEndian(data[0x0C..]) != data.Length)
        {
            throw new GameFileFormatException($"EMEVD : version 0x{version:X} ou taille inattendue.");
        }

        var (eventCount, eventsAt) = Table(data, 0x10);
        var (_, instructionsAt) = Table(data, 0x20);
        var (unknownCount, _) = Table(data, 0x30);
        var (layerCount, _) = Table(data, 0x40);
        var (_, parametersAt) = Table(data, 0x50);
        var (linkedCount, linkedAt) = Table(data, 0x60);
        var (_, argumentsAt) = Table(data, 0x70);
        var (stringsLength, stringsAt) = Table(data, 0x80);
        if (unknownCount != 0 || layerCount != 0)
        {
            throw new GameFileFormatException("EMEVD : couches d'instructions non prises en charge.");
        }

        var events = new List<EmevdEvent>((int)eventCount);
        for (var e = 0L; e < eventCount; e++)
        {
            var at = Slice(data, eventsAt + e * EventSize, EventSize);
            var instructions = new List<EmevdInstruction>();
            var instructionCount = Int64(at, 0x08);
            for (var i = 0L; i < instructionCount; i++)
            {
                var entry = Slice(data, instructionsAt + Int64(at, 0x10) + i * InstructionSize, InstructionSize);
                var length = Int64(entry, 0x08);
                var arguments = length == 0 ? [] : Slice(data, argumentsAt + Int64(entry, 0x10), length).ToArray();
                if (Int64(entry, 0x18) != None)
                {
                    throw new GameFileFormatException("EMEVD : couches d'instructions non prises en charge.");
                }

                instructions.Add(new EmevdInstruction(
                    BinaryPrimitives.ReadInt32LittleEndian(entry), BinaryPrimitives.ReadInt32LittleEndian(entry[4..]), arguments));
            }

            var parameters = new List<EmevdParameter>();
            var parameterCount = Int64(at, 0x18);
            for (var p = 0L; p < parameterCount; p++)
            {
                var entry = Slice(data, parametersAt + Int64(at, 0x20) + p * ParameterSize, ParameterSize);
                parameters.Add(new EmevdParameter(
                    Int64(entry, 0), Int64(entry, 0x08), Int64(entry, 0x10),
                    BinaryPrimitives.ReadInt32LittleEndian(entry[0x18..]), BinaryPrimitives.ReadInt32LittleEndian(entry[0x1C..])));
            }

            events.Add(new EmevdEvent(Int64(at, 0), BinaryPrimitives.ReadUInt32LittleEndian(at[0x28..]), instructions, parameters));
        }

        var linked = new List<long>((int)linkedCount);
        for (var l = 0L; l < linkedCount; l++)
        {
            linked.Add(Int64(Slice(data, linkedAt + l * 8, 8), 0));
        }

        var emevd = new Emevd(data[..SignatureSize].ToArray(), events, linked, Slice(data, stringsAt, stringsLength).ToArray());
        if (!emevd.Write().AsSpan().SequenceEqual(data))
        {
            throw new GameFileFormatException("EMEVD : agencement non standard, réécriture non garantie à l'identique.");
        }

        return emevd;
    }

    /// <summary>
    /// The game's layout: header, events, instructions, arguments (each 4-byte aligned, the block 16-byte aligned),
    /// parameters, linked files, strings; tables in event order.
    /// </summary>
    public byte[] Write()
    {
        var instructionCount = Events.Sum(e => e.Instructions.Count);
        var eventsAt = HeaderSize;
        var instructionsAt = eventsAt + Events.Count * EventSize;
        var argumentsAt = instructionsAt + instructionCount * InstructionSize;

        using var events = new MemoryStream();
        using var instructions = new MemoryStream();
        using var arguments = new MemoryStream();
        using var parameters = new MemoryStream();
        foreach (var e in Events)
        {
            Put(events, e.Id, e.Instructions.Count, instructions.Length, e.Parameters.Count, e.Parameters.Count > 0 ? parameters.Length : None);
            Put(events, (long)e.RestBehavior);
            foreach (var instruction in e.Instructions)
            {
                var offset = instruction.Arguments.IsEmpty ? None : arguments.Length;
                arguments.Write(instruction.Arguments.Span);
                Pad(arguments, 4);
                Put(instructions, (uint)instruction.Bank | ((long)instruction.Id << 32), instruction.Arguments.Length, offset, None);
            }

            foreach (var parameter in e.Parameters)
            {
                Put(parameters, parameter.InstructionIndex, parameter.TargetStartByte, parameter.SourceStartByte,
                    (uint)parameter.ByteCount | ((long)parameter.Unknown << 32));
            }
        }

        Pad(arguments, 16);
        var parametersAt = argumentsAt + arguments.Length;
        var linkedAt = parametersAt + parameters.Length;
        var stringsAt = linkedAt + LinkedFiles.Count * 8L;

        using var file = new MemoryStream();
        file.Write(_signature);
        file.Write(stackalloc byte[4]);  // the file size, set once known
        Put(file,
            Events.Count, eventsAt, instructionCount, instructionsAt, 0, argumentsAt, 0, argumentsAt,
            Events.Sum(e => e.Parameters.Count), parametersAt, LinkedFiles.Count, linkedAt,
            arguments.Length, argumentsAt, Strings.Length, stringsAt);
        events.WriteTo(file);
        instructions.WriteTo(file);
        arguments.WriteTo(file);
        parameters.WriteTo(file);
        foreach (var link in LinkedFiles)
        {
            Put(file, link);
        }

        file.Write(Strings.Span);
        var bytes = file.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(SignatureSize), bytes.Length);
        return bytes;
    }

    private static (long Count, long Offset) Table(ReadOnlySpan<byte> data, int at) => (Int64(data, at), Int64(data, at + 8));

    private static long Int64(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadInt64LittleEndian(data[at..]);

    private static ReadOnlySpan<byte> Slice(ReadOnlySpan<byte> data, long offset, long length)
    {
        if (offset < 0 || length < 0 || offset + length > data.Length)
        {
            throw new GameFileFormatException($"EMEVD : bloc 0x{offset:X} (+{length}) hors du fichier.");
        }

        return data.Slice((int)offset, (int)length);
    }

    private static void Put(MemoryStream stream, params ReadOnlySpan<long> values)
    {
        Span<byte> buffer = stackalloc byte[8];
        foreach (var value in values)
        {
            BinaryPrimitives.WriteInt64LittleEndian(buffer, value);
            stream.Write(buffer);
        }
    }

    private static void Pad(MemoryStream stream, int alignment)
    {
        while (stream.Length % alignment != 0)
        {
            stream.WriteByte(0);
        }
    }
}
