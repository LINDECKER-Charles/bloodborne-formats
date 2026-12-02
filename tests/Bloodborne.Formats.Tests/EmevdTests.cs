using System.Buffers.Binary;
using Bloodborne.Tests;

namespace Bloodborne.Formats.Tests;

public class EmevdTests
{
    [Fact]
    public void Added_events_instructions_and_parameters_read_back_as_written()
    {
        var emevd = Emevd.Read(EmptyFile());
        emevd.Events.Add(new EmevdEvent(0, 0, [new EmevdInstruction(2000, 0, Args(0, 9990, 0)), new EmevdInstruction(1014, 2)]));
        emevd.Events.Add(new EmevdEvent(
            9990,
            1,
            [new EmevdInstruction(2003, 2, Args(72100980, 1)), new EmevdInstruction(2004, 47)],
            [new EmevdParameter(0, 0, 4, 4, 0)]));

        var bytes = emevd.Write();
        var reread = Emevd.Read(bytes);

        Assert.Equal(bytes, reread.Write());
        Assert.Equal([0L, 9990L], reread.Events.Select(e => e.Id));
        var added = reread.Find(9990)!;
        Assert.Equal(1u, added.RestBehavior);
        Assert.True(added.Instructions[0].SameAs(new EmevdInstruction(2003, 2, Args(72100980, 1))));
        Assert.True(added.Instructions[1].Is(2004, 47));
        Assert.True(added.Instructions[1].Arguments.IsEmpty);
        Assert.Equal(new EmevdParameter(0, 0, 4, 4, 0), Assert.Single(added.Parameters));
    }

    [Fact]
    public void Unpadded_arguments_are_padded_to_four_bytes_and_keep_their_length()
    {
        var emevd = Emevd.Read(EmptyFile());
        emevd.Events.Add(new EmevdEvent(1, 0, [new EmevdInstruction(1003, 8, new byte[] { 0, 1, 21 }), new EmevdInstruction(2003, 2, Args(5, 1))]));

        var reread = Emevd.Read(emevd.Write());

        Assert.Equal(new byte[] { 0, 1, 21 }, reread.Events[0].Instructions[0].Arguments.ToArray());
        Assert.True(reread.Events[0].Instructions[1].SameAs(new EmevdInstruction(2003, 2, Args(5, 1))));
    }

    [Fact]
    public void A_file_with_a_wrong_size_or_layers_is_refused()
    {
        var wrongSize = EmptyFile();
        BinaryPrimitives.WriteInt32LittleEndian(wrongSize.AsSpan(0x0C), 0x91);
        var layers = EmptyFile();
        BinaryPrimitives.WriteInt64LittleEndian(layers.AsSpan(0x40), 1);

        Assert.Throws<GameFileFormatException>(() => Emevd.Read(wrongSize));
        Assert.Throws<GameFileFormatException>(() => Emevd.Read(layers));
        Assert.Throws<GameFileFormatException>(() => Emevd.Read(EmptyFile().AsSpan(0, 0x40)));
    }

    [Fact]
    public void A_layout_the_writer_would_not_reproduce_is_refused()
    {
        var emevd = Emevd.Read(EmptyFile());
        emevd.Events.Add(new EmevdEvent(1, 0, [new EmevdInstruction(2004, 47)]));
        var bytes = emevd.Write();
        // The game writes 0xFFFFFFFF as the argument offset of an instruction without arguments; 0 reads the same.
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(0x90 + 0x30 + 0x10), 0);

        var error = Assert.Throws<GameFileFormatException>(() => Emevd.Read(bytes));
        Assert.Contains("non standard", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_new_file_is_the_games_empty_zone_file()
    {
        var path = Path.Combine(TestGame.Require().Root, GamePaths.DataFolder, "event", "m21.emevd.dcx");

        Assert.Equal(Dcx.Decompress(File.ReadAllBytes(path)).Body, Emevd.Create().Write());
    }

    [Fact]
    public void Every_event_file_of_the_game_is_rewritten_byte_for_byte()
    {
        var game = TestGame.Require();
        var folder = Path.Combine(game.Root, GamePaths.DataFolder, "event");
        var files = Directory.GetFiles(folder, "*.emevd.dcx");

        Assert.NotEmpty(files);
        Assert.All(files, path =>
        {
            var body = Dcx.Decompress(File.ReadAllBytes(path)).Body;
            Assert.Equal(body, Emevd.Read(body).Write());
        });
    }

    [Fact]
    public void The_common_events_hold_the_constructor_and_no_bonfire_like_recovery()
    {
        var game = TestGame.Require();
        var common = Emevd.Read(Dcx.Decompress(File.ReadAllBytes(game.Resolve(GamePaths.CommonEvents))).Body);

        Assert.NotNull(common.Find(0));
        Assert.DoesNotContain(common.Events.SelectMany(e => e.Instructions), i => i.Is(2004, 47));
    }

    /// <summary>A valid event file without events (what the game ships as <c>m21.emevd</c>).</summary>
    private static byte[] EmptyFile()
    {
        var bytes = new byte[0x90];
        "EVD\0"u8.CopyTo(bytes);
        bytes[5] = 0xFF;
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0x08), 0xCC);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0x0C), 0x90);
        for (var at = 0x18; at < 0x90; at += 0x10)
        {
            BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(at), 0x90);
        }

        return bytes;
    }

    private static byte[] Args(params int[] values)
    {
        var bytes = new byte[values.Length * 4];
        for (var i = 0; i < values.Length; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(i * 4), values[i]);
        }

        return bytes;
    }
}
