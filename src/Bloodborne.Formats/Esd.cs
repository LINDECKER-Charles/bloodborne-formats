using System.Buffers.Binary;
using System.Text;

namespace Bloodborne.Formats;

/// <summary>A command <c>bank:id</c> run by a state or a passed condition; each argument is an expression (see <see cref="EsdBytecode"/>).</summary>
public sealed record EsdCommand(int Bank, int Id, IReadOnlyList<ReadOnlyMemory<byte>> Arguments)
{
    /// <summary>A command whose arguments are integer constants.</summary>
    public static EsdCommand WithIntegers(int bank, int id, params ReadOnlySpan<int> arguments)
    {
        var encoded = new ReadOnlyMemory<byte>[arguments.Length];
        for (var i = 0; i < arguments.Length; i++)
        {
            encoded[i] = EsdBytecode.IntConstant(arguments[i]);
        }

        return new EsdCommand(bank, id, encoded);
    }

    public override string ToString() =>
        $"{Bank}:{Id}({string.Join(", ", Arguments.Select(a => EsdBytecode.Disassemble(a)))})";
}

/// <summary>
/// A transition: an <see cref="Evaluator"/>, commands run when it passes, and either a <see cref="Target"/> state or
/// <see cref="Subconditions"/> (the game's conditions have one or the other, never both). One condition may be listed
/// by several states or conditions: the same instance is then written once and referenced from each list.
/// </summary>
public sealed class EsdCondition(EsdState? target, ReadOnlyMemory<byte> evaluator)
{
    public EsdState? Target { get; set; } = target;

    public ReadOnlyMemory<byte> Evaluator { get; set; } = evaluator;

    public List<EsdCommand> PassCommands { get; } = [];

    public List<EsdCondition> Subconditions { get; } = [];
}

public sealed class EsdState(long id)
{
    public long Id { get; set; } = id;

    public List<EsdCondition> Conditions { get; } = [];

    public List<EsdCommand> EntryCommands { get; } = [];

    public List<EsdCommand> ExitCommands { get; } = [];

    public List<EsdCommand> WhileCommands { get; } = [];
}

/// <summary>
/// A state machine ("state group"). Its first state is taken as the initial one: the file repeats its record after the
/// machine's states (in the game it is always state 0, so "first" and "id 0" cannot be told apart).
/// </summary>
public sealed class EsdMachine(long id)
{
    public long Id { get; } = id;

    public List<EsdState> States { get; } = [];

    public EsdState? FindState(long id) => States.SingleOrDefault(s => s.Id == id);
}

/// <summary>
/// A talk script (<c>t*.esd</c> of <c>script/talk/*.talkesdbnd.dcx</c>), the 64-bit little-endian "fsSL" variant
/// Bloodborne ships. Every table is laid out afresh on write, so machines, states, conditions and commands can be
/// added. <see cref="Read"/> only accepts a file that <see cref="Write"/> reproduces byte for byte (true of every
/// talk script of the game). Evaluators and arguments are kept as opaque expressions.
/// </summary>
public sealed class EsdScript
{
    private const int HeaderSize = 0x6C;
    private const int DataHeaderSize = 0x48;
    private const int MachineSize = 0x20;
    private const int StateSize = 0x48;
    private const int ConditionSize = 0x38;
    private const int CommandSize = 0x18;
    private const int ArgumentSize = 0x10;
    private const int HashSize = 0x10;
    private const long None = -1;

    /// <summary>16 bytes of the data header of unknown meaning (a hash or GUID per script), carried as they are.</summary>
    private readonly byte[] _unknown;

    private EsdScript(byte[] unknown, string name, List<EsdMachine> machines)
    {
        _unknown = unknown;
        Name = name;
        Machines = machines;
    }

    /// <summary>
    /// A script with no machine yet, named <paramref name="name"/>: the starting point of a fragment written from scratch.
    /// The 16 bytes of unknown meaning are zero.
    /// </summary>
    public static EsdScript Create(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        return new EsdScript(new byte[HashSize], name, []);
    }

    /// <summary>The script's own name (<c>t210304</c>), stored in the file.</summary>
    public string Name { get; }

    public List<EsdMachine> Machines { get; }

    public EsdMachine? FindMachine(long id) => Machines.SingleOrDefault(m => m.Id == id);

    public static EsdScript Read(ReadOnlySpan<byte> data)
    {
        if (data.Length < HeaderSize + DataHeaderSize || !data[..4].SequenceEqual("fsSL"u8))
        {
            throw new GameFileFormatException("ESD : en-tête fsSL absent.");
        }

        if (BinaryPrimitives.ReadInt32LittleEndian(data[0x14..]) != data.Length - HeaderSize)
        {
            throw new GameFileFormatException("ESD : taille déclarée différente de celle du fichier.");
        }

        var script = new Reader(data[HeaderSize..].ToArray()).Read();
        if (!script.Write().AsSpan().SequenceEqual(data))
        {
            throw new GameFileFormatException("ESD : agencement non standard, réécriture non garantie à l'identique.");
        }

        return script;
    }

    /// <summary>
    /// The game's layout, every offset relative to the end of the 0x6C-byte header. Data header; machine table;
    /// states, machine by machine, each machine followed by a copy of its initial state's record; conditions, first
    /// those of the states (state order) then their subconditions level by level, each once; commands, the states'
    /// (entry, exit, while) then the conditions' pass commands; arguments; condition lists (one per state, plus a copy
    /// of the initial state's after each machine, then the subcondition lists); expressions, unaligned; the name,
    /// UTF-16, at an even offset.
    /// </summary>
    public byte[] Write() => new Writer(this).Write();

    private sealed class Reader(byte[] data)
    {
        private readonly Dictionary<long, EsdState> _states = [];
        private readonly Dictionary<long, EsdCondition> _conditions = [];
        private readonly List<(EsdCondition Condition, long Target)> _targets = [];

        public EsdScript Read()
        {
            var unknown = Slice(4, HashSize).ToArray();
            var machineTable = Int64(0x18);
            var machineCount = Int64(0x20);
            var name = Slice(Int64(0x28), Int64(0x30) * 2);
            if (name.Length < 2 || name[^2] != 0 || name[^1] != 0)
            {
                throw new GameFileFormatException("ESD : nom du script non terminé.");
            }

            var machines = new List<EsdMachine>();
            var stateLists = new List<(EsdState State, long[] Record)>();
            Table(machineTable, machineCount, MachineSize);
            for (var m = 0L; m < machineCount; m++)
            {
                var at = machineTable + m * MachineSize;
                var machine = new EsdMachine(Int64(at));
                var statesAt = Int64(at + 8);
                var stateCount = Int64(at + 0x10);
                if (stateCount == 0)
                {
                    throw new GameFileFormatException($"ESD : la machine {machine.Id} n'a aucun état.");
                }

                Table(statesAt, stateCount, StateSize);
                for (var s = 0L; s < stateCount; s++)
                {
                    var record = Int64s(statesAt + s * StateSize, 9);
                    var state = new EsdState(record[0]);
                    if (!_states.TryAdd(statesAt + s * StateSize, state))
                    {
                        throw new GameFileFormatException($"ESD : état 0x{statesAt + s * StateSize:X} partagé entre machines.");
                    }

                    machine.States.Add(state);
                    stateLists.Add((state, record));
                }

                machines.Add(machine);
            }

            foreach (var (state, record) in stateLists)
            {
                state.Conditions.AddRange(Conditions(record[1], record[2]));
                state.EntryCommands.AddRange(Commands(record[3], record[4]));
                state.ExitCommands.AddRange(Commands(record[5], record[6]));
                state.WhileCommands.AddRange(Commands(record[7], record[8]));
            }

            foreach (var (condition, target) in _targets)
            {
                condition.Target = target == None ? null
                    : _states.GetValueOrDefault(target)
                      ?? throw new GameFileFormatException($"ESD : condition visant 0x{target:X}, qui n'est pas un état.");
            }

            return new EsdScript(unknown, Encoding.Unicode.GetString(name[..^2]), machines);
        }

        private List<EsdCondition> Conditions(long offset, long count)
        {
            Table(offset, count, 8);
            var conditions = new List<EsdCondition>((int)count);
            for (var i = 0L; i < count; i++)
            {
                conditions.Add(Condition(Int64(offset + i * 8)));
            }

            return conditions;
        }

        private EsdCondition Condition(long offset)
        {
            if (_conditions.TryGetValue(offset, out var known))
            {
                return known;
            }

            var record = Int64s(offset, 7);
            var condition = new EsdCondition(null, Slice(record[5], record[6]).ToArray());
            _conditions.Add(offset, condition);
            _targets.Add((condition, record[0]));
            condition.PassCommands.AddRange(Commands(record[1], record[2]));
            condition.Subconditions.AddRange(Conditions(record[3], record[4]));
            return condition;
        }

        private List<EsdCommand> Commands(long offset, long count)
        {
            Table(offset, count, CommandSize);
            var commands = new List<EsdCommand>((int)count);
            for (var i = 0L; i < count; i++)
            {
                var at = offset + i * CommandSize;
                var argumentsAt = Int64(at + 8);
                var argumentCount = Int64(at + 0x10);
                Table(argumentsAt, argumentCount, ArgumentSize);
                var arguments = new ReadOnlyMemory<byte>[argumentCount];
                for (var a = 0L; a < argumentCount; a++)
                {
                    var entry = argumentsAt + a * ArgumentSize;
                    arguments[a] = Slice(Int64(entry), Int64(entry + 8)).ToArray();
                }

                commands.Add(new EsdCommand(Int32(at), Int32(at + 4), arguments));
            }

            return commands;
        }

        private void Table(long offset, long count, int entrySize)
        {
            if (count < 0 || count > data.Length / entrySize)
            {
                throw new GameFileFormatException($"ESD : table de {count} entrées en 0x{offset:X} hors du fichier.");
            }

            Slice(offset, count * entrySize);
        }

        private long[] Int64s(long offset, int count)
        {
            var span = Slice(offset, count * 8L);
            var values = new long[count];
            for (var i = 0; i < count; i++)
            {
                values[i] = BinaryPrimitives.ReadInt64LittleEndian(span[(i * 8)..]);
            }

            return values;
        }

        private long Int64(long offset) => BinaryPrimitives.ReadInt64LittleEndian(Slice(offset, 8));

        private int Int32(long offset) => BinaryPrimitives.ReadInt32LittleEndian(Slice(offset, 4));

        /// <summary>A block of the data; an empty one may carry any offset (the game writes -1).</summary>
        private ReadOnlySpan<byte> Slice(long offset, long length)
        {
            if (length == 0)
            {
                return [];
            }

            if (offset < 0 || length < 0 || offset > data.Length || length > data.Length - offset)
            {
                throw new GameFileFormatException($"ESD : bloc 0x{offset:X} (+{length}) hors du fichier.");
            }

            return data.AsSpan((int)offset, (int)length);
        }
    }

    private sealed class Writer
    {
        private readonly EsdScript _script;
        private readonly List<EsdState> _states = [];
        private readonly Dictionary<EsdState, long> _stateOffsets = new(ReferenceEqualityComparer.Instance);
        private readonly List<EsdCondition> _conditions = [];
        private readonly Dictionary<EsdCondition, int> _conditionIndexes = new(ReferenceEqualityComparer.Instance);
        private readonly List<EsdCommand> _commands = [];

        // Index in _commands of each state's entry, exit and while lists, then of each condition's pass list.
        private readonly List<int> _stateCommands = [];
        private readonly List<int> _passCommands = [];

        public Writer(EsdScript script)
        {
            _script = script;
            var at = (long)DataHeaderSize + script.Machines.Count * MachineSize;
            foreach (var machine in script.Machines)
            {
                if (machine.States.Count == 0)
                {
                    throw new InvalidOperationException($"ESD : la machine {machine.Id} n'a aucun état.");
                }

                foreach (var state in machine.States)
                {
                    if (!_stateOffsets.TryAdd(state, at))
                    {
                        throw new InvalidOperationException($"ESD : l'état {state.Id} figure deux fois dans le script.");
                    }

                    _states.Add(state);
                    at += StateSize;
                }

                at += StateSize;  // the copy of the initial state
            }

            foreach (var condition in _states.SelectMany(s => s.Conditions))
            {
                AddCondition(condition);
            }

            for (var i = 0; i < _conditions.Count; i++)
            {
                _conditions[i].Subconditions.ForEach(AddCondition);
            }

            foreach (var state in _states)
            {
                foreach (var list in CommandLists(state))
                {
                    _stateCommands.Add(_commands.Count);
                    _commands.AddRange(list);
                }
            }

            foreach (var condition in _conditions)
            {
                if (condition.Target is { } target && !_stateOffsets.ContainsKey(target))
                {
                    throw new InvalidOperationException($"ESD : une condition vise l'état {target.Id}, absent de toute machine du script.");
                }

                _passCommands.Add(_commands.Count);
                _commands.AddRange(condition.PassCommands);
            }
        }

        public byte[] Write()
        {
            var machineCount = _script.Machines.Count;
            var statesAt = (long)DataHeaderSize + machineCount * MachineSize;
            var stateCount = _states.Count + machineCount;
            var conditionsAt = statesAt + stateCount * StateSize;
            var commandsAt = conditionsAt + (long)_conditions.Count * ConditionSize;
            var argumentsAt = commandsAt + (long)_commands.Count * CommandSize;
            var argumentCount = _commands.Sum(c => c.Arguments.Count);
            var listsAt = argumentsAt + (long)argumentCount * ArgumentSize;

            var (lists, stateLists, subconditionLists) = ConditionLists();
            var expressionsAt = listsAt + lists.Count * 8L;
            var (expressions, evaluatorOffsets, argumentOffsets) = Expressions(expressionsAt);
            var expressionsEnd = expressionsAt + expressions.Length;
            var nameAt = expressionsEnd + (expressionsEnd & 1);
            var name = Encoding.Unicode.GetBytes(_script.Name + "\0");

            using var data = new MemoryStream();
            Put32(data, 1);
            data.Write(_script._unknown);
            Put32(data, 0);
            Put(data, machineCount > 0 ? DataHeaderSize : None, machineCount, nameAt, name.Length / 2, None, None);

            var stateAt = statesAt;
            foreach (var machine in _script.Machines)
            {
                Put(data, machine.Id, stateAt, machine.States.Count, stateAt);
                stateAt += (machine.States.Count + 1L) * StateSize;
            }

            var stateIndex = 0;
            foreach (var machine in _script.Machines)
            {
                var initialIndex = stateIndex;
                foreach (var state in machine.States)
                {
                    PutState(data, state, stateIndex++);
                }

                PutState(data, machine.States[0], initialIndex);
            }

            for (var i = 0; i < _conditions.Count; i++)
            {
                var condition = _conditions[i];
                Put(data,
                    condition.Target is { } target ? _stateOffsets[target] : None,
                    ListOffset(commandsAt + (long)_passCommands[i] * CommandSize, condition.PassCommands.Count), condition.PassCommands.Count,
                    ListOffset(listsAt + subconditionLists[i] * 8L, condition.Subconditions.Count), condition.Subconditions.Count,
                    evaluatorOffsets[i], condition.Evaluator.Length);
            }

            var argumentIndex = 0;
            foreach (var command in _commands)
            {
                Put(data, (uint)command.Bank | ((long)command.Id << 32),
                    ListOffset(argumentsAt + (long)argumentIndex * ArgumentSize, command.Arguments.Count), command.Arguments.Count);
                argumentIndex += command.Arguments.Count;
            }

            argumentIndex = 0;
            foreach (var argument in _commands.SelectMany(c => c.Arguments))
            {
                Put(data, argumentOffsets[argumentIndex++], argument.Length);
            }

            foreach (var condition in lists)
            {
                Put(data, conditionsAt + (long)_conditionIndexes[condition] * ConditionSize);
            }

            data.Write(expressions);
            data.Write(new byte[nameAt - expressionsEnd]);
            data.Write(name);

            var size = checked((int)data.Length);
            using var file = new MemoryStream(HeaderSize + size);
            file.Write("fsSL"u8);
            Put32(file,
                1, 2, 2, 0x54, size, 6, DataHeaderSize, 1, MachineSize, machineCount, StateSize, stateCount,
                ConditionSize, _conditions.Count, CommandSize, _commands.Count, ArgumentSize, argumentCount,
                checked((int)listsAt), lists.Count, checked((int)expressionsEnd), name.Length / 2, size, 0, size, 0);
            data.WriteTo(file);
            return file.ToArray();

            void PutState(MemoryStream stream, EsdState state, int index)
            {
                var commands = CommandLists(state);
                Put(stream, state.Id, ListOffset(listsAt + stateLists[index] * 8L, state.Conditions.Count), state.Conditions.Count);
                for (var k = 0; k < commands.Length; k++)
                {
                    Put(stream, ListOffset(commandsAt + (long)_stateCommands[index * 3 + k] * CommandSize, commands[k].Count), commands[k].Count);
                }
            }
        }

        /// <summary>The condition lists in file order, with where each state's and each condition's list starts.</summary>
        private (List<EsdCondition> Lists, int[] StateLists, int[] SubconditionLists) ConditionLists()
        {
            var lists = new List<EsdCondition>();
            var stateLists = new int[_states.Count];
            var index = 0;
            foreach (var machine in _script.Machines)
            {
                foreach (var state in machine.States)
                {
                    stateLists[index++] = lists.Count;
                    lists.AddRange(state.Conditions);
                }

                // The game writes the initial state's list again, but its copy record points to the first one.
                lists.AddRange(machine.States[0].Conditions);
            }

            var subconditionLists = new int[_conditions.Count];
            for (var i = 0; i < _conditions.Count; i++)
            {
                subconditionLists[i] = lists.Count;
                lists.AddRange(_conditions[i].Subconditions);
            }

            return (lists, stateLists, subconditionLists);
        }

        /// <summary>
        /// The expression block in the game's order: the evaluators of the states' conditions; then, state by state,
        /// the evaluators of its subconditions not yet written (level by level) and its commands' arguments; then
        /// the pass commands' arguments.
        /// </summary>
        private (byte[] Bytes, long[] EvaluatorOffsets, long[] ArgumentOffsets) Expressions(long at)
        {
            using var block = new MemoryStream();
            var evaluatorOffsets = new long[_conditions.Count];
            Array.Fill(evaluatorOffsets, None);
            var argumentOffsets = new List<long>();

            foreach (var condition in _states.SelectMany(s => s.Conditions))
            {
                AddEvaluator(condition);
            }

            for (var s = 0; s < _states.Count; s++)
            {
                var pending = _states[s].Conditions.SelectMany(c => c.Subconditions).ToList();
                for (var i = 0; i < pending.Count; i++)
                {
                    if (AddEvaluator(pending[i]))
                    {
                        pending.AddRange(pending[i].Subconditions);
                    }
                }

                CommandLists(_states[s]).SelectMany(l => l).ToList().ForEach(AddArguments);
            }

            _conditions.SelectMany(c => c.PassCommands).ToList().ForEach(AddArguments);
            return (block.ToArray(), evaluatorOffsets, [.. argumentOffsets]);

            bool AddEvaluator(EsdCondition condition)
            {
                var index = _conditionIndexes[condition];
                if (evaluatorOffsets[index] != None)
                {
                    return false;
                }

                evaluatorOffsets[index] = at + block.Length;
                block.Write(condition.Evaluator.Span);
                return true;
            }

            void AddArguments(EsdCommand command)
            {
                foreach (var argument in command.Arguments)
                {
                    argumentOffsets.Add(at + block.Length);
                    block.Write(argument.Span);
                }
            }
        }

        private void AddCondition(EsdCondition condition)
        {
            if (_conditionIndexes.TryAdd(condition, _conditions.Count))
            {
                _conditions.Add(condition);
            }
        }

        private static List<EsdCommand>[] CommandLists(EsdState state) => [state.EntryCommands, state.ExitCommands, state.WhileCommands];

        private static long ListOffset(long offset, int count) => count > 0 ? offset : None;

        private static void Put(MemoryStream stream, params ReadOnlySpan<long> values)
        {
            Span<byte> buffer = stackalloc byte[8];
            foreach (var value in values)
            {
                BinaryPrimitives.WriteInt64LittleEndian(buffer, value);
                stream.Write(buffer);
            }
        }

        private static void Put32(MemoryStream stream, params ReadOnlySpan<int> values)
        {
            Span<byte> buffer = stackalloc byte[4];
            foreach (var value in values)
            {
                BinaryPrimitives.WriteInt32LittleEndian(buffer, value);
                stream.Write(buffer);
            }
        }
    }
}
