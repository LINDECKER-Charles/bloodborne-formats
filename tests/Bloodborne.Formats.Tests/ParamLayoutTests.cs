namespace Bloodborne.Formats.Tests;

public class ParamLayoutTests
{
    [Fact]
    public void Bit_fields_share_a_unit_from_its_least_significant_bit()
    {
        var layout = Layout(Field("id", "s32", 4), Bits("a", "u8", 1), Bits("b", "u8", 3), Field("next", "u8", 1));

        Assert.Equal((4, 0), Position(layout, "a"));
        Assert.Equal((4, 1), Position(layout, "b"));
        Assert.Equal(5, layout["next"].Offset);
        Assert.Equal(6, layout.RowSize);
    }

    [Fact]
    public void Dummy8_padding_bits_close_a_u8_unit_like_the_game_does()
    {
        // EQUIP_PARAM_GOODS_ST ends its last flag byte with "pad0:3" (dummy8) after five u8 flags.
        var fields = Enumerable.Range(0, 5).Select(i => Bits($"flag{i}", "u8", 1)).Append(Bits("pad0", "dummy8", 3))
            .Append(Field("maxRepositoryNum", "s16", 2)).ToArray();

        var layout = Layout(fields);

        Assert.Equal((0, 5), Position(layout, "pad0"));
        Assert.Equal(1, layout["maxRepositoryNum"].Offset);
        Assert.Equal(3, layout.RowSize);
    }

    [Fact]
    public void A_bit_field_that_does_not_fit_starts_a_new_unit()
    {
        var layout = Layout(Bits("a", "u8", 6), Bits("b", "u8", 3));

        Assert.Equal((0, 0), Position(layout, "a"));
        Assert.Equal((1, 0), Position(layout, "b"));
        Assert.Equal(2, layout.RowSize);
    }

    [Fact]
    public void A_bit_field_of_another_width_starts_a_new_unit()
    {
        var layout = Layout(Bits("a", "u8", 1), Bits("b", "u16", 1), Bits("c", "u16", 4));

        Assert.Equal((0, 0), Position(layout, "a"));
        Assert.Equal((1, 0), Position(layout, "b"));
        Assert.Equal((1, 1), Position(layout, "c"));
        Assert.Equal(2, layout["b"].Size);
        Assert.Equal(3, layout.RowSize);
    }

    [Fact]
    public void Set_bits_leaves_the_other_bits_of_the_unit_alone()
    {
        var layout = Layout(Bits("a", "u8", 1), Bits("b", "u8", 2), Bits("c", "u8", 5));
        var data = new byte[] { 0b1111_1000 };
        var row = new ParamRow(1, 0, data, layout);

        row.SetBits(layout["a"], 1);
        row.SetBits(layout["b"], 2);

        Assert.Equal(0b1111_1101, data[0]);
        Assert.Equal(31, row.GetInteger("c"));
        Assert.True(row.GetFlag("a"));
        Assert.Throws<ArgumentOutOfRangeException>(() => row.SetBits(layout["b"], 4));
    }

    [Fact]
    public void Set_integer_writes_only_its_own_bytes_and_refuses_what_its_type_cannot_hold()
    {
        var layout = Layout(Field("before", "u8", 1), Field("maxRepositoryNum", "s16", 2), Field("after", "u8", 1));
        var data = new byte[] { 0xAA, 0, 0, 0xBB };
        var row = new ParamRow(1, 0, data, layout);

        row.SetInteger("maxRepositoryNum", 999);

        Assert.Equal(new byte[] { 0xAA, 0xE7, 0x03, 0xBB }, data);
        Assert.Equal(999, row.GetInteger("maxRepositoryNum"));
        Assert.Throws<ArgumentOutOfRangeException>(() => row.SetInteger("maxRepositoryNum", short.MaxValue + 1));
    }

    [Fact]
    public void Set_integer_writes_a_bit_field_through_its_bits_and_refuses_a_negative_value()
    {
        var layout = Layout(Bits("a", "u8", 1), Bits("b", "u8", 3), Bits("c", "u8", 4));
        var data = new byte[] { 0xF1 };
        var row = new ParamRow(1, 0, data, layout);

        row.SetInteger("b", 5);
        row.SetInteger("a", 0);

        Assert.Equal(new byte[] { 0xFA }, data);
        Assert.Equal((0L, 5L, 15L), (row.GetInteger("a"), row.GetInteger("b"), row.GetInteger("c")));
        Assert.Throws<ArgumentOutOfRangeException>(() => row.SetInteger("b", 8));
        Assert.Throws<ArgumentOutOfRangeException>(() => row.SetInteger("a", -1));
    }

    [Theory]
    [InlineData("isAutoReplenish:1", "isAutoReplenish", 1, null)]
    [InlineData("hasTarget : 1", "hasTarget", 1, null)]
    [InlineData("pad[2]", "pad", null, 2)]
    [InlineData("maxNum", "maxNum", null, null)]
    public void Internal_names_give_bit_sizes_and_array_lengths(string internalName, string name, int? bits, int? length)
    {
        Assert.Equal((name, bits, length), ParamDef.ParseInternalName(internalName, "TEST_ST"));
    }

    private static ParamLayout Layout(params ParamDefField[] fields) => ParamLayout.Compute("TEST_ST", fields);

    private static (int Offset, int Bit) Position(ParamLayout layout, string name) => (layout[name].Offset, layout[name].BitOffset);

    private static ParamDefField Field(string name, string type, int bytes) =>
        new(name, type, type, bytes, null, null, 0, 0, 0, name, string.Empty);

    private static ParamDefField Bits(string name, string type, int bits) =>
        new(name, type, type, type == "u16" ? 2 : 1, bits, null, 0, 0, 1, name, string.Empty);
}
