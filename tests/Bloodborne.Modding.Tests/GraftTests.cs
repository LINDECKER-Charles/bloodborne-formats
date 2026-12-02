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

        Assert.Contains(error.Problems, p => p.Contains("banque 6", StringComparison.Ordinal));
        Assert.Contains(error.Problems, p => p.Contains("pas de sortie de machine", StringComparison.Ordinal));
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
        Func<EsdMachine, EsdState, EsdState>? body = null)
    {
        var script = Script(bases.Find(LampBundle)!.Read(), "t241000.esd");
        var machine = new EsdMachine(0);
        var hook = new EsdState(0);
        var back = new EsdState(1);
        machine.States.Add(hook);
        machine.States.Add(back);
        var start = (body ?? Default)(machine, back);
        hook.Conditions.Add(new EsdCondition(start, EsdBytecode.CallEquals(hookFunction, [], 0)));
        script.Machines.Clear();
        script.Machines.Add(machine);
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
