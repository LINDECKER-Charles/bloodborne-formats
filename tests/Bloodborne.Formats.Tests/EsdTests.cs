using Bloodborne.Tests;

namespace Bloodborne.Formats.Tests;

public class EsdTests
{
    private const string DollBundle = "m21_00_00_00";
    private const string DollScript = "t210304.esd";

    [Fact]
    public void Every_talk_script_of_the_game_is_rewritten_byte_for_byte()
    {
        var scripts = 0;
        foreach (var (bundle, archive, entry) in GameTalkScripts(TestGame.Require()))
        {
            var data = archive.Open(entry).Span;
            var script = EsdScript.Read(data);
            var name = $"{Path.GetFileName(bundle)}/{entry.Name}";
            Assert.True(script.Write().AsSpan().SequenceEqual(data), name);
            Assert.True(script.Machines.DistinctBy(m => m.Id).Count() == script.Machines.Count, $"{name}: machine ids repeat");
            Assert.All(script.Machines, m => Assert.True(m.States.DistinctBy(s => s.Id).Count() == m.States.Count, $"{name}: state ids repeat"));
            scripts++;
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"{scripts} talk scripts rewritten identically.");
        Assert.True(scripts > 0);
    }

    [Fact]
    public void Conditions_the_game_shares_are_read_as_one_instance()
    {
        var game = TestGame.Require();
        var shared = 0;
        foreach (var (_, archive, entry) in GameTalkScripts(game))
        {
            var script = EsdScript.Read(archive.Open(entry).Span);
            var references = script.Machines.SelectMany(m => m.States).SelectMany(s => s.Conditions)
                .Concat(script.Machines.SelectMany(m => m.States).SelectMany(s => s.Conditions).SelectMany(c => c.Subconditions))
                .GroupBy(c => c, ReferenceEqualityComparer.Instance);
            shared += references.Count(g => g.Count() > 1);
        }

        Assert.True(shared > 0, "The game's scripts share conditions between states: the reader must keep them as one instance.");
    }

    [Fact]
    public void A_doll_dialogue_branch_survives_script_bundle_and_dcx_round_trips()
    {
        var game = TestGame.Require();
        var container = Dcx.Decompress(File.ReadAllBytes(game.Resolve(GamePaths.TalkScripts(DollBundle))));
        var archive = Bnd4Archive.Read(container.Body);
        var dollEntry = archive.Find(DollScript);
        var script = EsdScript.Read(archive.Open(dollEntry).Span);
        var machine = script.FindMachine(1)!;
        var talk = machine.FindState(1)!;
        var originalConditions = talk.Conditions.ToList();
        var newId = machine.States.Max(s => s.Id) + 1;

        var reward = new EsdState(newId);
        reward.EntryCommands.Add(EsdCommand.WithIntegers(1, 47, 8, 0, 8));
        reward.Conditions.Add(new EsdCondition(talk, EsdBytecode.True));
        machine.States.Add(reward);
        talk.Conditions.Insert(0, new EsdCondition(reward, EsdBytecode.CallEquals(15, [72100970], 1)));

        var edited = script.Write();
        var rebuilt = archive.Rebuild(new Dictionary<int, byte[]> { [dollEntry.Id] = edited });
        var dcx = Dcx.Compress(container.Header, rebuilt);
        var body = Dcx.Decompress(dcx).Body;
        Assert.Equal(rebuilt, body);

        var reread = Bnd4Archive.Read(body);
        Assert.Equal(archive.Entries.Select(e => (e.Id, e.Path)), reread.Entries.Select(e => (e.Id, e.Path)));
        Assert.All(reread.Entries, e => Assert.Equal(0, e.Offset % 16));
        foreach (var entry in archive.Entries.Where(e => e.Id != dollEntry.Id))
        {
            Assert.True(archive.Open(entry).Span.SequenceEqual(reread.Open(reread.FindById(entry.Id)).Span), entry.Name);
        }

        var dollData = reread.Open(reread.FindById(dollEntry.Id)).ToArray();
        Assert.Equal(edited, dollData);
        var doll = EsdScript.Read(dollData);
        Assert.Equal(dollData, doll.Write());

        var rereadTalk = doll.FindMachine(1)!.FindState(1)!;
        Assert.Equal(originalConditions.Count + 1, rereadTalk.Conditions.Count);
        var gate = rereadTalk.Conditions[0];
        Assert.Equal("4F826A2C4C04854195A1", Convert.ToHexString(gate.Evaluator.Span));
        var rereadReward = Assert.IsType<EsdState>(gate.Target);
        Assert.Same(rereadReward, doll.FindMachine(1)!.FindState(newId));
        var command = Assert.Single(rereadReward.EntryCommands);
        Assert.Equal((1, 47), (command.Bank, command.Id));
        Assert.Equal(["48A1", "40A1", "48A1"], command.Arguments.Select(a => Convert.ToHexString(a.Span)));
        var back = Assert.Single(rereadReward.Conditions);
        Assert.Same(rereadTalk, back.Target);
        Assert.Equal("41A1", Convert.ToHexString(back.Evaluator.Span));
    }

    [Fact]
    public void Added_machines_states_and_conditions_round_trip()
    {
        var script = EsdScript.Read(MinimalScript());
        var machine = new EsdMachine(0x7FFFFFF0);
        var first = new EsdState(0);
        var second = new EsdState(1);
        var shared = new EsdCondition(second, EsdBytecode.True);
        var branch = new EsdCondition(null, EsdBytecode.CallCompare(1, [], EsdComparison.Greater, 5));
        branch.Subconditions.Add(shared);
        branch.PassCommands.Add(EsdCommand.WithIntegers(7, -1, 0));
        first.Conditions.AddRange([branch, shared]);
        first.WhileCommands.Add(new EsdCommand(1, 68, [EsdBytecode.FloatConstant(0.5f)]));
        second.ExitCommands.Add(new EsdCommand(1, 0, [EsdBytecode.TextConstant("待機")]));
        machine.States.AddRange([first, second]);
        script.Machines.Add(machine);

        var bytes = script.Write();
        var reread = EsdScript.Read(bytes);

        Assert.Equal(bytes, reread.Write());
        var rereadFirst = reread.FindMachine(0x7FFFFFF0)!.FindState(0)!;
        var rereadBranch = rereadFirst.Conditions[0];
        Assert.Null(rereadBranch.Target);
        Assert.Same(rereadFirst.Conditions[1], Assert.Single(rereadBranch.Subconditions));
        Assert.Equal("7:-1(0 end)", Assert.Single(rereadBranch.PassCommands).ToString());
        Assert.Equal("\"待機\" end", EsdBytecode.Disassemble(Assert.Single(reread.FindMachine(0x7FFFFFF0)!.FindState(1)!.ExitCommands).Arguments[0]));
    }

    [Fact]
    public void Writing_refuses_a_target_outside_the_script_and_a_machine_without_states()
    {
        var stray = EsdScript.Read(MinimalScript());
        var machine = new EsdMachine(1);
        var state = new EsdState(0);
        state.Conditions.Add(new EsdCondition(new EsdState(9), EsdBytecode.True));
        machine.States.Add(state);
        stray.Machines.Add(machine);
        var empty = EsdScript.Read(MinimalScript());
        empty.Machines.Add(new EsdMachine(2));

        Assert.Throws<InvalidOperationException>(stray.Write);
        Assert.Throws<InvalidOperationException>(empty.Write);
    }

    [Fact]
    public void A_layout_the_writer_would_not_reproduce_is_refused()
    {
        var data = MinimalScript();
        // The data header's two unknown-block offsets are -1 in every game script; 0 parses the same.
        BitConverter.GetBytes(0L).CopyTo(data, 0x6C + 0x38);

        var error = Assert.Throws<GameFileFormatException>(() => EsdScript.Read(data));
        Assert.Contains("non standard", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Truncated_or_foreign_data_is_refused()
    {
        var data = MinimalScript();

        Assert.Throws<GameFileFormatException>(() => EsdScript.Read(data.AsSpan(0, 0x80)));
        data[0] = (byte)'X';
        Assert.Throws<GameFileFormatException>(() => EsdScript.Read(data));
    }

    internal static IEnumerable<(string Bundle, Bnd4Archive Archive, Bnd4Entry Entry)> GameTalkScripts(GameInstall game)
    {
        var bundles = Directory.GetFiles(Path.Combine(game.Root, GamePaths.DataFolder, GamePaths.TalkFolder), "*.talkesdbnd.dcx");
        Assert.NotEmpty(bundles);
        foreach (var bundle in bundles.Order(StringComparer.Ordinal))
        {
            var archive = Bnd4Archive.Read(Dcx.Decompress(File.ReadAllBytes(bundle)).Body);
            foreach (var entry in archive.Entries.Where(e => e.Name.EndsWith(".esd", StringComparison.OrdinalIgnoreCase)))
            {
                yield return (bundle, archive, entry);
            }
        }
    }

    /// <summary>A script without machines, as the game ships <c>t290601.esd</c>, built by hand.</summary>
    private static byte[] MinimalScript()
    {
        var data = new List<byte>();
        void Int32(int value) => data.AddRange(BitConverter.GetBytes(value));
        void Int64(long value) => data.AddRange(BitConverter.GetBytes(value));
        data.AddRange("fsSL"u8.ToArray());
        foreach (var value in new[] { 1, 2, 2, 0x54, 0x58, 6, 0x48, 1, 0x20, 0, 0x48, 0, 0x38, 0, 0x18, 0, 0x10, 0, 0x48, 0, 0x48, 8, 0x58, 0, 0x58, 0 })
        {
            Int32(value);
        }

        Int32(1);
        data.AddRange(Enumerable.Range(1, 16).Select(i => (byte)i));
        Int32(0);
        foreach (var value in new long[] { -1, 0, 0x48, 8, -1, -1 })
        {
            Int64(value);
        }

        data.AddRange(System.Text.Encoding.Unicode.GetBytes("t000000\0"));
        return [.. data];
    }
}
