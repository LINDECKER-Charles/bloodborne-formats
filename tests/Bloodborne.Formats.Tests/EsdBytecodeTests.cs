using Bloodborne.Tests;

namespace Bloodborne.Formats.Tests;

public class EsdBytecodeTests
{
    [Theory]
    [InlineData(0, "40A1")]
    [InlineData(1, "41A1")]
    [InlineData(63, "7FA1")]
    [InlineData(-1, "3FA1")]
    [InlineData(-64, "00A1")]
    [InlineData(64, "8240000000A1")]
    [InlineData(-65, "82BFFFFFFFA1")]
    [InlineData(2000, "82D0070000A1")]
    public void Integers_use_one_byte_from_minus_64_to_63_and_an_int32_otherwise(int value, string expected) =>
        Assert.Equal(expected, Hex(EsdBytecode.IntConstant(value)));

    [Fact]
    public void Floats_are_0x80_and_a_float32_and_strings_utf16_with_a_null() =>
        Assert.Equal(("800000003FA1", "A5855F5F6A0000A1"), (Hex(EsdBytecode.FloatConstant(0.5f)), Hex(EsdBytecode.TextConstant("待機"))));

    [Fact]
    public void A_flag_test_pushes_the_function_its_argument_calls_then_compares()
    {
        Assert.Equal("4F826A2C4C04854195A1", Hex(EsdBytecode.CallEquals(15, [72100970], 1)));
        Assert.Equal("41844594A1", Hex(EsdBytecode.CallCompare(1, [], EsdComparison.Greater, 5)));
        Assert.Equal("41A1", Hex(EsdBytecode.True));
    }

    [Fact]
    public void Calls_with_more_arguments_than_the_game_uses_are_refused() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => EsdBytecode.CallEquals(1, [1, 2, 3, 4, 5, 6], 0));

    [Fact]
    public void Disassemble_names_constants_calls_and_comparisons()
    {
        Assert.Equal("15 72100970 call/1 1 == end", EsdBytecode.Disassemble(EsdBytecode.CallEquals(15, [72100970], 1)));
        Assert.Equal("1 call/0 op:A6 3.4 <= && end", EsdBytecode.Disassemble(Convert.FromHexString("4184A6813333333333330B409198A1")));
        Assert.Equal("op:82 <truncated>", EsdBytecode.Disassemble(new byte[] { 0x82, 0x01 }));
    }

    /// <summary>Each encoding the helper produces is one the game's own scripts contain, byte for byte.</summary>
    [Fact]
    public void The_encodings_appear_in_the_game_scripts()
    {
        var expressions = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (_, archive, entry) in EsdTests.GameTalkScripts(TestGame.Require()))
        {
            foreach (var state in EsdScript.Read(archive.Open(entry).Span).Machines.SelectMany(m => m.States))
            {
                var conditions = new List<EsdCondition>(state.Conditions);
                for (var i = 0; i < conditions.Count; i++)
                {
                    conditions.AddRange(conditions[i].Subconditions);
                }

                expressions.UnionWith(conditions.Select(c => Hex(c.Evaluator)));
                expressions.UnionWith(state.EntryCommands.Concat(state.ExitCommands).Concat(state.WhileCommands)
                    .Concat(conditions.SelectMany(c => c.PassCommands))
                    .SelectMany(c => c.Arguments).Select(Hex));
            }
        }

        Assert.Contains(Hex(EsdBytecode.True), expressions);
        Assert.Contains(Hex(EsdBytecode.IntConstant(8)), expressions);
        Assert.Contains(Hex(EsdBytecode.IntConstant(0)), expressions);
        Assert.Contains(Hex(EsdBytecode.IntConstant(-1)), expressions);
        Assert.Contains(Hex(EsdBytecode.IntConstant(2000)), expressions);
        Assert.Contains(Hex(EsdBytecode.TextConstant("待機")), expressions);
        Assert.Contains(Hex(EsdBytecode.FloatConstant(0.5f)), expressions);
        Assert.Contains(Hex(EsdBytecode.CallEquals(15, [72400393], 1)), expressions);
        Assert.Contains(Hex(EsdBytecode.CallEquals(15, [72500337], 0)), expressions);
    }

    private static string Hex(ReadOnlyMemory<byte> bytes) => Convert.ToHexString(bytes.Span);
}
