using Bloodborne.Formats;

namespace Bloodborne.Modding.Merging;

/// <summary>
/// A validated graft (standard § 4.3). The graft machine (id 0, or the only machine) has state 0 for the hook
/// conditions, state 1 for "back to the carrier's hook state", and states 2+ for the graft itself. Any other machine is
/// a helper the graft calls (bank 6), copied into the carrier's script under a fresh id.
/// </summary>
internal sealed class GraftFragment
{
    public const long HookId = 0;
    public const long ReturnId = 1;
    public const long GraftMachineId = 0;

    /// <summary>Bank of the calls to a machine; the command id is the machine's id.</summary>
    public const int CallBank = 6;

    /// <summary>Bank of the "return" command a called machine runs on its way out (<c>7:-1</c> in the game).</summary>
    public const int ReturnBank = 7;

    /// <summary>The game numbers its called machines down from <c>0x7FFFFFFF</c>; root machines are 0 or 1.</summary>
    private const long CalledMachineFloor = 0x7F000000;

    private readonly EsdState _hook;
    private readonly EsdState _return;
    private readonly IReadOnlyList<EsdState> _body;
    private readonly IReadOnlyList<EsdMachine> _helpers;

    private GraftFragment(EsdState hook, EsdState @return, IReadOnlyList<EsdState> body, IReadOnlyList<EsdMachine> helpers)
    {
        _hook = hook;
        _return = @return;
        _body = body;
        _helpers = helpers;
    }

    public static GraftFragment Parse(string owner, ReadOnlySpan<byte> data)
    {
        var script = EsdScript.Read(data);
        var machine = script.Machines.Count == 1 ? script.Machines[0] : script.FindMachine(GraftMachineId);
        if (machine is null)
        {
            throw new BbmodException($"{owner} : {script.Machines.Count} machines ; la machine 0 (la greffe) est obligatoire " +
                                     "dès qu'il y en a plusieurs.");
        }

        var problems = new List<string>();
        var hook = machine.FindState(HookId);
        var back = machine.FindState(ReturnId);
        if (hook is null || back is null)
        {
            throw new BbmodException($"{owner} : les états 0 (accroche) et 1 (retour) sont obligatoires.");
        }

        // A hook condition may run pass commands (the in-game-proven bridge clears its request flag this way), but the
        // hook state runs none of its own: it is not a state of the carrier.
        if (hook.Conditions.Count == 0 || hook.EntryCommands.Count + hook.ExitCommands.Count + hook.WhileCommands.Count > 0)
        {
            problems.Add($"{owner} : l'état 0 doit avoir au moins une condition et aucune commande d'entrée, de sortie ou de maintien.");
        }

        if (back.Conditions.Count > 0 || Commands(back).Any())
        {
            problems.Add($"{owner} : l'état 1 (retour) doit être vide.");
        }

        var helpers = script.Machines.Where(m => m != machine).ToList();
        var helperIds = helpers.Select(m => m.Id).ToHashSet();
        foreach (var each in script.Machines)
        {
            if (each.States.Any(s => s.Id < 0) || each.States.Select(s => s.Id).Distinct().Count() != each.States.Count)
            {
                problems.Add($"{owner} : machine {each.Id} : identifiants d'état négatifs ou en double.");
            }

            problems.AddRange(BadCalls(owner, each, helperIds));
        }

        var body = machine.States.Where(s => s.Id > ReturnId).OrderBy(s => s.Id).ToList();
        var members = machine.States.ToHashSet();
        foreach (var state in body.Prepend(hook))
        {
            // As in the game: a condition either groups subconditions (no target of its own) or is a transition.
            foreach (var condition in Flatten(state.Conditions))
            {
                if (condition.Subconditions.Count > 0)
                {
                    if (condition.Target is not null)
                    {
                        problems.Add($"{owner} : état {state.Id} : une condition à sous-conditions n'a pas de cible.");
                    }
                }
                else if (condition.Target is null || condition.Target == hook || !members.Contains(condition.Target))
                {
                    problems.Add($"{owner} : état {state.Id} : chaque transition doit viser un état du fragment autre que 0 " +
                                 "(pas de sortie de machine).");
                }
            }

            if (Commands(state).Any(c => c.Bank == ReturnBank))
            {
                problems.Add($"{owner} : état {state.Id} : la greffe revient par l'état 1, pas par une commande de retour.");
            }
        }

        problems.AddRange(Unreachable(owner, hook, back, body));
        foreach (var helper in helpers)
        {
            problems.AddRange(HelperProblems(owner, helper));
        }

        problems.AddRange(CallCycles(owner, helpers));
        problems.AddRange(ArgumentProblems(owner, machine, helpers));
        return problems.Count == 0 ? new GraftFragment(hook, back, body, helpers) : throw new BbmodException(problems);
    }

    /// <summary>
    /// Copies the helpers into <paramref name="script"/> under fresh ids, below its lowest called machine, and the graft
    /// into <paramref name="machine"/> after its highest state id; returns the hook conditions to insert.
    /// </summary>
    public IReadOnlyList<EsdCondition> CopyInto(EsdScript script, EsdMachine machine, EsdState carrierHook)
    {
        var lowest = script.Machines.Where(m => m.Id >= CalledMachineFloor).Select(m => m.Id).DefaultIfEmpty(0x80000000).Min();
        var calls = new Dictionary<int, int>();
        foreach (var helper in _helpers)
        {
            calls[(int)helper.Id] = (int)--lowest;
        }

        foreach (var helper in _helpers)
        {
            var map = helper.States.ToDictionary(s => s, s => new EsdState(s.Id));
            var copy = new EsdMachine(calls[(int)helper.Id]);
            copy.States.AddRange(helper.States.Select(s => CopyState(s, map[s], map, calls)));
            script.Machines.Add(copy);
        }

        var next = machine.States.Max(s => s.Id) + 1;
        var states = new Dictionary<EsdState, EsdState> { [_return] = carrierHook };
        foreach (var state in _body)
        {
            states[state] = new EsdState(next++);
        }

        machine.States.AddRange(_body.Select(s => CopyState(s, states[s], states, calls)));
        return [.. _hook.Conditions.Select(c => Copy(c, states, calls))];
    }

    private static EsdState CopyState(EsdState state, EsdState copy, Dictionary<EsdState, EsdState> states, Dictionary<int, int> calls)
    {
        copy.EntryCommands.AddRange(state.EntryCommands.Select(c => Copy(c, calls)));
        copy.ExitCommands.AddRange(state.ExitCommands.Select(c => Copy(c, calls)));
        copy.WhileCommands.AddRange(state.WhileCommands.Select(c => Copy(c, calls)));
        copy.Conditions.AddRange(state.Conditions.Select(c => Copy(c, states, calls)));
        return copy;
    }

    private static EsdCommand Copy(EsdCommand command, Dictionary<int, int> calls) =>
        new(command.Bank, command.Bank == CallBank ? calls[command.Id] : command.Id,
            [.. command.Arguments.Select(a => (ReadOnlyMemory<byte>)a.ToArray())]);

    private static EsdCondition Copy(EsdCondition condition, Dictionary<EsdState, EsdState> states, Dictionary<int, int> calls)
    {
        var copy = new EsdCondition(condition.Target is null ? null : states[condition.Target], condition.Evaluator.ToArray());
        copy.PassCommands.AddRange(condition.PassCommands.Select(c => Copy(c, calls)));
        copy.Subconditions.AddRange(condition.Subconditions.Select(c => Copy(c, states, calls)));
        return copy;
    }

    private static IEnumerable<string> BadCalls(string owner, EsdMachine machine, HashSet<long> helperIds) =>
        machine.States.SelectMany(Commands)
            .Where(c => c.Bank == CallBank && !helperIds.Contains(c.Id))
            .Select(c => c.Id).Distinct()
            .Select(id => $"{owner} : machine {machine.Id} : appel de la machine {id}, qui n'est pas une machine du fragment.");

    /// <summary>
    /// A helper starts at state 0, keeps its transitions inside itself, returns through a target-less condition that
    /// runs the return command (bank 7), and every state of it is reached from state 0 and leads to a return.
    /// </summary>
    private static IEnumerable<string> HelperProblems(string owner, EsdMachine helper)
    {
        var where = $"{owner} : machine {helper.Id}";
        if (helper.FindState(0) is not { } start)
        {
            yield return $"{where} : l'état 0 (départ) est obligatoire.";
            yield break;
        }

        var members = helper.States.ToHashSet();
        var returning = new HashSet<EsdState>();
        foreach (var state in helper.States)
        {
            foreach (var condition in Flatten(state.Conditions).Where(c => c.Subconditions.Count == 0))
            {
                if (condition.Target is null)
                {
                    if (!condition.PassCommands.Any(c => c.Bank == ReturnBank))
                    {
                        yield return $"{where} : état {state.Id} : une condition sans cible doit revenir (commande de banque 7).";
                    }

                    returning.Add(state);
                }
                else if (!members.Contains(condition.Target))
                {
                    yield return $"{where} : état {state.Id} : une transition sort de la machine.";
                }
            }
        }

        var edges = helper.States.ToDictionary(s => s, s => Flatten(s.Conditions).Select(c => c.Target).OfType<EsdState>().ToList());
        var fromStart = Walk(start, s => edges[s]);
        var toReturn = returning.SelectMany(r => Walk(r, s => edges.Where(e => e.Value.Contains(s)).Select(e => e.Key))).ToHashSet();
        foreach (var state in helper.States)
        {
            if (!fromStart.Contains(state))
            {
                yield return $"{where} : l'état {state.Id} n'est jamais atteint depuis l'état 0.";
            }

            if (!toReturn.Contains(state))
            {
                yield return $"{where} : l'état {state.Id} ne revient jamais : l'appelant resterait bloqué.";
            }
        }
    }

    /// <summary>A helper may call other helpers, never itself, directly or not.</summary>
    private static IEnumerable<string> CallCycles(string owner, IReadOnlyList<EsdMachine> helpers)
    {
        var calls = helpers.ToDictionary(
            h => h.Id,
            h => h.States.SelectMany(Commands).Where(c => c.Bank == CallBank).Select(c => (long)c.Id).Distinct().ToList());
        foreach (var helper in helpers)
        {
            var reached = calls[helper.Id].SelectMany(id => Walk(id, x => calls.GetValueOrDefault(x) ?? []));
            if (reached.Contains(helper.Id))
            {
                yield return $"{owner} : machine {helper.Id} : appel récursif.";
            }
        }
    }

    /// <summary>
    /// The graft runs in the carrier's root machine, which no call passes arguments to: it reads none. A helper reads
    /// only arguments every call to it passes.
    /// </summary>
    private static IEnumerable<string> ArgumentProblems(string owner, EsdMachine graft, IReadOnlyList<EsdMachine> helpers)
    {
        if (ArgumentsRead(graft).Count > 0)
        {
            yield return $"{owner} : la greffe lit un argument de machine (k B8), que la machine racine du porteur n'a pas.";
        }

        var needed = helpers.ToDictionary(h => h.Id, h => ArgumentsRead(h));
        foreach (var helper in helpers.Where(h => needed[h.Id].Contains(-1)))
        {
            yield return $"{owner} : machine {helper.Id} : un argument de machine lu à un indice calculé.";
        }

        var calls = helpers.Prepend(graft)
            .SelectMany(m => m.States.SelectMany(Commands).Where(c => c.Bank == CallBank && needed.ContainsKey(c.Id)).Select(c => (Caller: m, Call: c)));
        foreach (var (caller, call) in calls)
        {
            var count = needed[call.Id].DefaultIfEmpty(-1).Max() + 1;
            if (call.Arguments.Count < count)
            {
                yield return $"{owner} : machine {caller.Id} : appel de la machine {call.Id} avec {call.Arguments.Count} argument(s), " +
                             $"elle en lit {count}.";
            }
        }
    }

    private static HashSet<int> ArgumentsRead(EsdMachine machine) =>
        machine.States
            .SelectMany(s => Flatten(s.Conditions).Select(c => c.Evaluator).Concat(Commands(s).SelectMany(c => c.Arguments)))
            .SelectMany(b => EsdBytecode.ArgumentsRead(b))
            .ToHashSet();

    private static IEnumerable<EsdCommand> Commands(EsdState state) =>
        state.EntryCommands.Concat(state.ExitCommands).Concat(state.WhileCommands)
            .Concat(Flatten(state.Conditions).SelectMany(c => c.PassCommands));

    private static IEnumerable<EsdCondition> Flatten(IEnumerable<EsdCondition> conditions) =>
        conditions.SelectMany(c => Flatten(c.Subconditions).Prepend(c));

    /// <summary>Every graft state must be reachable from the hook and lead back to the return state.</summary>
    private static IEnumerable<string> Unreachable(string owner, EsdState hook, EsdState back, IReadOnlyList<EsdState> body)
    {
        var edges = body.Prepend(hook).ToDictionary(
            s => s,
            s => Flatten(s.Conditions).Select(c => c.Target).OfType<EsdState>().ToList());
        var fromHook = Walk(hook, s => edges.GetValueOrDefault(s) ?? []);
        var toReturn = Walk(back, s => edges.Where(e => e.Value.Contains(s)).Select(e => e.Key));
        foreach (var state in body)
        {
            if (!fromHook.Contains(state))
            {
                yield return $"{owner} : l'état {state.Id} n'est atteint par aucune condition d'accroche.";
            }

            if (!toReturn.Contains(state))
            {
                yield return $"{owner} : l'état {state.Id} ne revient jamais à l'état 1 : le porteur resterait bloqué.";
            }
        }
    }

    private static HashSet<T> Walk<T>(T start, Func<T, IEnumerable<T>> next)
        where T : notnull
    {
        var seen = new HashSet<T> { start };
        var pending = new Stack<T>([start]);
        while (pending.TryPop(out var item))
        {
            foreach (var other in next(item).Where(seen.Add))
            {
                pending.Push(other);
            }
        }

        return seen;
    }
}
