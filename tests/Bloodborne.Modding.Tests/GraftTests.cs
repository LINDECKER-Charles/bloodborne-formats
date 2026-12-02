using System.Security.Cryptography;
using Bloodborne.Formats;
using Bloodborne.Modding;
using Bloodborne.Modding.Merging;

namespace Bloodborne.Modding.Tests;

public sealed class GraftTests
{
    private const string LampBundle = "script/talk/m24_01_00_00.talkesdbnd.dcx";
    private const string Lamp = "m24_01_00_00/t241000.esd";

    [Fact]
    public void Every_carrier_of_the_catalogue_has_the_expected_root_in_the_game()
    {
        var bases = GameBases.Require();
        var problems = new List<string>();
        foreach (var bundle in CarrierCatalog.All.GroupBy(c => c.Bundle))
        {
            var archive = Bnd4Archive.Read(Dcx.Decompress(bases.Find(bundle.Key)!.Read()).Body);
            foreach (var carrier in bundle)
            {
                var script = EsdScript.Read(archive.Open(archive.Find(carrier.Script)).Span);
                if (CarrierCatalog.CheckShape(script, carrier) is { } problem)
                {
                    problems.Add(problem);
                }
            }
        }

        Assert.Empty(problems);
    }

    [Theory]
    [InlineData("lamp", 53)]
    [InlineData("lamp-main", 44)]
    [InlineData("lamp-chalice", 9)]
    [InlineData("doll", 3)]
    [InlineData(Lamp, 1)]
    public void Carrier_names_resolve(string name, int count) => Assert.Equal(count, CarrierCatalog.Resolve([name]).Count);

    [Fact]
    public void An_unknown_carrier_is_refused() => Assert.Throws<BbmodException>(() => CarrierCatalog.Resolve(["m99_00_00_00/t990000.esd"]));

    [Fact]
    public void A_graft_hooks_first_and_its_states_come_back_to_the_carrier()
    {
        var bases = GameBases.Require();
        using var temp = new TempFolder();
        var package = Graft(temp, "seller", bases, Lamp, hookFunction: 52);
        var before = Script(bases.Find(LampBundle)!.Read(), "t241000.esd");
        var lastId = before.FindMachine(0)!.States.Max(s => s.Id);

        var after = Script(Merger.Merge([package], bases).Files[LampBundle], "t241000.esd");

        var root = after.FindMachine(0)!;
        var hook = root.FindState(Carrier.HookState)!;
        var graft = hook.Conditions[0];
        Assert.Equal(EsdBytecode.CallEquals(52, [], 0).ToArray(), graft.Evaluator.ToArray());
        Assert.Equal(lastId + 1, graft.Target!.Id);
        Assert.Same(hook, graft.Target.Conditions.Single().Target);
        Assert.Equal(before.FindMachine(0)!.FindState(1)!.Conditions.Count + 1, hook.Conditions.Count);
        Assert.Equal(before.FindMachine(0)!.States.Count + 1, root.States.Count);
    }

    [Fact]
    public void Grafts_of_several_packages_hook_in_package_order()
    {
        var bases = GameBases.Require();
        using var temp = new TempFolder();
        var first = Graft(temp, "first", bases, Lamp, hookFunction: 52, order: 1);
        var second = Graft(temp, "second", bases, Lamp, hookFunction: 53, order: 2);

        var hook = Script(Merger.Merge([second, first], bases).Files[LampBundle], "t241000.esd").FindMachine(0)!.FindState(1)!;

        Assert.Equal(EsdBytecode.CallEquals(52, [], 0).ToArray(), hook.Conditions[0].Evaluator.ToArray());
        Assert.Equal(EsdBytecode.CallEquals(53, [], 0).ToArray(), hook.Conditions[1].Evaluator.ToArray());
        Assert.NotEqual(hook.Conditions[0].Target!.Id, hook.Conditions[1].Target!.Id);
    }

    [Fact]
    public void Scripts_without_a_graft_stay_byte_identical()
    {
        var bases = GameBases.Require();
        using var temp = new TempFolder();
        var package = Graft(temp, "seller", bases, Lamp, hookFunction: 52);
        var original = Bnd4Archive.Read(Dcx.Decompress(bases.Find(LampBundle)!.Read()).Body);

        var merged = Bnd4Archive.Read(Dcx.Decompress(Merger.Merge([package], bases).Files[LampBundle]).Body);

        foreach (var entry in original.Entries.Where(e => e.Name != "t241000.esd"))
        {
            Assert.Equal(original.Open(entry).ToArray(), merged.Open(merged.Find(entry.Name)).ToArray());
        }
    }

    [Fact]
    public void A_graft_on_every_lamp_writes_each_talk_bundle_once()
    {
        var bases = GameBases.Require();
        using var temp = new TempFolder();
        var package = Graft(temp, "seller", bases, "lamp", hookFunction: 52);

        var result = Merger.Merge([package], bases);

        Assert.Equal(CarrierCatalog.Resolve(["lamp"]).Select(c => c.Bundle).Distinct().Count(), result.Files.Count);
    }

    [Fact]
    public void A_condition_grouping_subconditions_is_accepted_as_the_game_writes_it()
    {
        var bases = GameBases.Require();
        using var temp = new TempFolder();
        var package = Graft(temp, "grouped", bases, Lamp, hookFunction: 52, body: (machine, back) =>
        {
            var work = new EsdState(2);
            var group = new EsdCondition(null, EsdBytecode.True);
            group.Subconditions.Add(new EsdCondition(back, EsdBytecode.CallEquals(53, [], 0)));
            group.Subconditions.Add(new EsdCondition(back, EsdBytecode.True));
            work.Conditions.Add(group);
            machine.States.Add(work);
            return work;
        });

        var hook = Script(Merger.Merge([package], bases).Files[LampBundle], "t241000.esd").FindMachine(0)!.FindState(1)!;

        var copied = hook.Conditions[0].Target!.Conditions.Single();
        Assert.Null(copied.Target);
        Assert.All(copied.Subconditions, c => Assert.Same(hook, c.Target));
    }

    [Fact]
    public void A_state_that_never_returns_is_refused()
    {
        var bases = GameBases.Require();
        using var temp = new TempFolder();
        var package = Graft(temp, "stuck", bases, Lamp, hookFunction: 52, body: (machine, _) =>
        {
            var loop = new EsdState(2);
            loop.Conditions.Add(new EsdCondition(loop, EsdBytecode.True));
            machine.States.Add(loop);
            return loop;
        });

        var error = Assert.Throws<BbmodException>(() => Merger.Merge([package], bases));

        Assert.Contains("ne revient jamais", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_graft_that_calls_a_machine_or_leaves_it_is_refused()
    {
        var bases = GameBases.Require();
        using var temp = new TempFolder();
        var package = Graft(temp, "caller", bases, Lamp, hookFunction: 52, body: (machine, back) =>
        {
            var call = new EsdState(2);
            call.EntryCommands.Add(EsdCommand.WithIntegers(6, 1000));
            call.Conditions.Add(new EsdCondition(back, EsdBytecode.True));
            call.Conditions.Add(new EsdCondition(null, EsdBytecode.True));
            machine.States.Add(call);
            return call;
        });

        var error = Assert.Throws<BbmodException>(() => Merger.Merge([package], bases));

        Assert.Contains(error.Problems, p => p.Contains("pas une machine du fragment", StringComparison.Ordinal));
        Assert.Contains(error.Problems, p => p.Contains("pas de sortie de machine", StringComparison.Ordinal));
    }

    [Fact]
    public void The_bridge_the_game_ran_in_diag_v5_is_rebuilt_byte_for_byte()
    {
        // The repair tool's diag v5 (2026-12-02) grafted this request/answer bridge on the 4 lamps of Central Yharnam,
        // and the game ran it: answers far from the lamps, exactly one debit. SHA-256 of the 4 scripts it shipped.
        const int Request = 72100990, Ok = 72100991, Ko = 72100992;
        string[] proven =
        [
            "9178dab3a5558adbc63f0c4041737e48c27f3e54700f50a73e0b2d8dd4da0bbf",
            "8200af71ddbf80e1cb0df8f22b1fb6ba4c625a1e843a5eba40ac34d0683db126",
            "b012f864df4991be55878fe5466231b658410cb5ea6c1d385486d4a6bc7df1a4",
            "823d7d42ca192793db63d629cf781ae7458689c4da32925d81a9b0c7aec1d163",
        ];
        var bases = GameBases.Require();
        var script = EsdScript.Create("bridge");
        var machine = new EsdMachine(0);
        EsdState hook = new(0), back = new(1), check = new(2), paid = new(3), shortOf = new(4);
        machine.States.AddRange([hook, back, check, paid, shortOf]);
        var request = new EsdCondition(check, EsdExpression.Call(15, EsdExpression.Constant(Request)).Is(EsdComparison.Equal, 1).ToBytecode());
        request.PassCommands.Add(EsdCommand.WithIntegers(1, 11, Request, 0));
        hook.Conditions.Add(request);
        var enough = EsdExpression.Call(45, EsdExpression.Constant(8), EsdExpression.Constant(4), EsdExpression.Constant(1000));
        check.Conditions.Add(new EsdCondition(paid, enough.Is(EsdComparison.Equal, 1).ToBytecode()));
        check.Conditions.Add(new EsdCondition(shortOf, EsdBytecode.True));
        paid.EntryCommands.Add(EsdCommand.WithIntegers(1, 47, 8, 1, 1000));
        paid.EntryCommands.Add(EsdCommand.WithIntegers(1, 11, Ok, 1));
        paid.Conditions.Add(new EsdCondition(back, EsdBytecode.True));
        shortOf.EntryCommands.Add(EsdCommand.WithIntegers(1, 11, Ko, 1));
        shortOf.Conditions.Add(new EsdCondition(back, EsdBytecode.True));
        script.Machines.Add(machine);
        using var temp = new TempFolder();
        var carriers = Enumerable.Range(0, 4).Select(n => $"m24_01_00_00/t24100{n}.esd").ToList();
        var package = Packages.Write(temp["bridge"], "bridge", [new EsdPatch(carriers, "talk/bridge.esd")],
            files: new Dictionary<string, byte[]> { ["talk/bridge.esd"] = script.Write() });

        var merged = Bnd4Archive.Read(Dcx.Decompress(Merger.Merge([package], bases).Files[LampBundle]).Body);

        var hashes = Enumerable.Range(0, 4)
            .Select(n => Convert.ToHexStringLower(SHA256.HashData(merged.Open(merged.Find($"t24100{n}.esd")).Span)));
        Assert.Equal(proven, hashes);
    }

    [Fact]
    public void A_graft_calls_its_helpers_under_fresh_machine_ids()
    {
        var bases = GameBases.Require();
        using var temp = new TempFolder();
        var outer = Helper(7, calls: 9);
        var inner = Helper(9, calls: null);
        var package = Graft(temp, "helped", bases, Lamp, hookFunction: 52, helpers: [outer, inner], body: (machine, back) =>
        {
            var work = new EsdState(2);
            work.EntryCommands.Add(new EsdCommand(6, 7, [EsdExpression.Constant(3).ToBytecode()]));
            var done = new EsdCondition(null, EsdExpression.CallFinished.ToBytecode());
            done.Subconditions.Add(new EsdCondition(back, EsdBytecode.True));
            work.Conditions.Add(done);
            machine.States.Add(work);
            return work;
        });
        var before = Script(bases.Find(LampBundle)!.Read(), "t241000.esd");
        var lowest = before.Machines.Where(m => m.Id > 1).Min(m => m.Id);

        var after = Script(Merger.Merge([package], bases).Files[LampBundle], "t241000.esd");

        Assert.Equal([.. before.Machines.Select(m => m.Id), lowest - 1, lowest - 2], after.Machines.Select(m => m.Id));
        var graft = after.FindMachine(0)!.FindState(1)!.Conditions[0].Target!;
        Assert.Equal((int)(lowest - 1), graft.EntryCommands.Single().Id);
        Assert.Equal((int)(lowest - 2), after.FindMachine(lowest - 1)!.FindState(1)!.EntryCommands.Single().Id);
    }

    [Fact]
    public void A_helper_that_recurses_or_never_returns_is_refused()
    {
        var bases = GameBases.Require();
        using var temp = new TempFolder();
        var looping = new EsdMachine(7);
        var start = new EsdState(0);
        start.EntryCommands.Add(EsdCommand.WithIntegers(6, 7));
        start.Conditions.Add(new EsdCondition(start, EsdBytecode.True));
        looping.States.Add(start);
        var package = Graft(temp, "looping", bases, Lamp, hookFunction: 52, helpers: [looping]);

        var error = Assert.Throws<BbmodException>(() => Merger.Merge([package], bases));

        Assert.Contains(error.Problems, p => p.Contains("appel récursif", StringComparison.Ordinal));
        Assert.Contains(error.Problems, p => p.Contains("ne revient jamais", StringComparison.Ordinal));
    }

    [Fact]
    public void A_call_passing_fewer_arguments_than_the_helper_reads_is_refused()
    {
        var bases = GameBases.Require();
        using var temp = new TempFolder();
        var reader = Helper(7, calls: null);
        var flag = new EsdCondition(reader.FindState(2)!, EsdExpression.Call(15, EsdExpression.Argument(1)).Is(EsdComparison.Equal, 1).ToBytecode());
        reader.FindState(1)!.Conditions.Insert(0, flag);
        var package = Graft(temp, "short", bases, Lamp, hookFunction: 52, helpers: [reader], body: (machine, back) =>
        {
            var work = new EsdState(2);
            work.EntryCommands.Add(new EsdCommand(6, 7, [EsdExpression.Constant(3).ToBytecode()]));
            var done = new EsdCondition(null, EsdExpression.CallFinished.ToBytecode());
            done.Subconditions.Add(new EsdCondition(back, EsdBytecode.True));
            work.Conditions.Add(done);
            machine.States.Add(work);
            return work;
        });

        var error = Assert.Throws<BbmodException>(() => Merger.Merge([package], bases));

        Assert.Contains(error.Problems, p => p.Contains("avec 1 argument(s), elle en lit 2", StringComparison.Ordinal));
    }

    /// <summary>A called machine: state 0 goes to 1, which (optionally) calls <paramref name="calls"/>, then returns.</summary>
    private static EsdMachine Helper(long id, int? calls)
    {
        var machine = new EsdMachine(id);
        EsdState start = new(0), work = new(1), done = new(2);
        start.Conditions.Add(new EsdCondition(work, EsdBytecode.True));
        if (calls is { } callee)
        {
            work.EntryCommands.Add(EsdCommand.WithIntegers(6, callee));
            var finished = new EsdCondition(null, EsdExpression.CallFinished.ToBytecode());
            finished.Subconditions.Add(new EsdCondition(done, EsdBytecode.True));
            work.Conditions.Add(finished);
        }
        else
        {
            work.EntryCommands.Add(EsdCommand.WithIntegers(1, 11, 72100999, 1));
            work.Conditions.Add(new EsdCondition(done, EsdBytecode.True));
        }

        var back = new EsdCondition(null, EsdBytecode.True);
        back.PassCommands.Add(EsdCommand.WithIntegers(7, -1, 0));
        done.Conditions.Add(back);
        machine.States.AddRange([start, work, done]);
        return machine;
    }

    /// <summary>
    /// A package grafting onto <paramref name="carrier"/>: state 0 hooks on <c>f&lt;hookFunction&gt;() == 0</c> to the body,
    /// whose default is one state running a command and going back.
    /// </summary>
    private static ModPackage Graft(
        TempFolder temp,
        string id,
        GameBases bases,
        string carrier,
        int hookFunction,
        int order = 0,
        Func<EsdMachine, EsdState, EsdState>? body = null,
        IReadOnlyList<EsdMachine>? helpers = null)
    {
        _ = bases;
        var script = EsdScript.Create("graft");
        var machine = new EsdMachine(0);
        var hook = new EsdState(0);
        var back = new EsdState(1);
        machine.States.Add(hook);
        machine.States.Add(back);
        var start = (body ?? Default)(machine, back);
        hook.Conditions.Add(new EsdCondition(start, EsdBytecode.CallEquals(hookFunction, [], 0)));
        script.Machines.Add(machine);
        script.Machines.AddRange(helpers ?? []);
        return Packages.Write(temp[id], id, [new EsdPatch([carrier], "talk/graft.esd")], order: order,
            files: new Dictionary<string, byte[]> { ["talk/graft.esd"] = script.Write() });

        static EsdState Default(EsdMachine machine, EsdState back)
        {
            var work = new EsdState(2);
            work.EntryCommands.Add(EsdCommand.WithIntegers(1, 52, 3, 1000, -1));
            work.Conditions.Add(new EsdCondition(back, EsdBytecode.True));
            machine.States.Add(work);
            return work;
        }
    }

    private static EsdScript Script(byte[] bundle, string name)
    {
        var archive = Bnd4Archive.Read(Dcx.Decompress(bundle).Body);
        return EsdScript.Read(archive.Open(archive.Find(name)).Span);
    }
}
