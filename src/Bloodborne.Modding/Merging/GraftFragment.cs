using Bloodborne.Formats;

namespace Bloodborne.Modding.Merging;

/// <summary>
/// A validated graft (standard § 4.3): a one-machine ESD whose state 0 holds the hook conditions, state 1 stands for
/// "back to the carrier's hook state", and states 2+ are the graft itself.
/// </summary>
internal sealed class GraftFragment
{
    public const long HookId = 0;
    public const long ReturnId = 1;

    private readonly EsdState _hook;
    private readonly EsdState _return;
    private readonly IReadOnlyList<EsdState> _body;

    private GraftFragment(EsdState hook, EsdState @return, IReadOnlyList<EsdState> body)
    {
        _hook = hook;
        _return = @return;
        _body = body;
    }

    public static GraftFragment Parse(string owner, ReadOnlySpan<byte> data)
    {
        var script = EsdScript.Read(data);
        if (script.Machines is not [var machine])
        {
            throw new BbmodException($"{owner} : une seule machine attendue, {script.Machines.Count} trouvée(s).");
        }

        var problems = new List<string>();
        var hook = machine.FindState(HookId);
        var back = machine.FindState(ReturnId);
        if (hook is null || back is null)
        {
            throw new BbmodException($"{owner} : les états 0 (accroche) et 1 (retour) sont obligatoires.");
        }

        if (hook.Conditions.Count == 0 || Commands(hook).Any())
        {
            problems.Add($"{owner} : l'état 0 doit avoir au moins une condition et aucune commande.");
        }

        if (back.Conditions.Count > 0 || Commands(back).Any())
        {
            problems.Add($"{owner} : l'état 1 (retour) doit être vide.");
        }

        var body = machine.States.Where(s => s.Id > ReturnId).OrderBy(s => s.Id).ToList();
        if (machine.States.Any(s => s.Id < 0) || machine.States.Select(s => s.Id).Distinct().Count() != machine.States.Count)
        {
            problems.Add($"{owner} : identifiants d'état négatifs ou en double.");
        }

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

            if (Commands(state).Any(c => c.Bank == 6))
            {
                problems.Add($"{owner} : état {state.Id} : appel de machine (banque 6) interdit dans une greffe.");
            }
        }

        problems.AddRange(Unreachable(owner, hook, back, body));
        return problems.Count == 0 ? new GraftFragment(hook, back, body) : throw new BbmodException(problems);
    }

    /// <summary>Copies the graft into <paramref name="machine"/> after its highest state id; returns the hook conditions to insert.</summary>
    public IReadOnlyList<EsdCondition> CopyInto(EsdMachine machine, EsdState carrierHook)
    {
        var next = machine.States.Max(s => s.Id) + 1;
        var map = new Dictionary<EsdState, EsdState> { [_return] = carrierHook };
        foreach (var state in _body)
        {
            map[state] = new EsdState(next++);
        }

        foreach (var state in _body)
        {
            var copy = map[state];
            copy.EntryCommands.AddRange(state.EntryCommands.Select(Copy));
            copy.ExitCommands.AddRange(state.ExitCommands.Select(Copy));
            copy.WhileCommands.AddRange(state.WhileCommands.Select(Copy));
            copy.Conditions.AddRange(state.Conditions.Select(c => Copy(c, map)));
            machine.States.Add(copy);
        }

        return [.. _hook.Conditions.Select(c => Copy(c, map))];
    }

    private static EsdCommand Copy(EsdCommand command) =>
        new(command.Bank, command.Id, [.. command.Arguments.Select(a => (ReadOnlyMemory<byte>)a.ToArray())]);

    private static EsdCondition Copy(EsdCondition condition, Dictionary<EsdState, EsdState> map)
    {
        var copy = new EsdCondition(condition.Target is null ? null : map[condition.Target], condition.Evaluator.ToArray());
        copy.PassCommands.AddRange(condition.PassCommands.Select(Copy));
        copy.Subconditions.AddRange(condition.Subconditions.Select(c => Copy(c, map)));
        return copy;
    }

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

    private static HashSet<EsdState> Walk(EsdState start, Func<EsdState, IEnumerable<EsdState>> next)
    {
        var seen = new HashSet<EsdState> { start };
        var pending = new Stack<EsdState>([start]);
        while (pending.TryPop(out var state))
        {
            foreach (var other in next(state).Where(seen.Add))
            {
                pending.Push(other);
            }
        }

        return seen;
    }
}
