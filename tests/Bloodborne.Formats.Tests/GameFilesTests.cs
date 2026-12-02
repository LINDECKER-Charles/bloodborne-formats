using Bloodborne.Tests;

namespace Bloodborne.Formats.Tests;

/// <summary>Against the user's own dump (skipped without one, see <see cref="TestGame"/>).</summary>
public class GameFilesTests
{
    [Fact]
    public void Every_param_table_reads_with_the_layout_of_its_paramdef()
    {
        var game = TestGame.Require();
        var defs = ParamDefCatalog.Load(game);
        var archive = GameParamArchive.Read(File.ReadAllBytes(game.Resolve(GamePaths.GameParam)));

        // ParamTable.Read checks the row stride against the computed row size.
        var tables = archive.Archive.Entries.Select(entry => archive.Open(entry.Name, defs)).ToList();

        Assert.Equal(65, tables.Count);
        Assert.All(tables, table => Assert.NotEmpty(table.Rows));
    }

    [Fact]
    public void Goods_layout_matches_the_known_flag_byte()
    {
        var game = TestGame.Require();
        var layout = ParamDefCatalog.Load(game).Layout("EQUIP_PARAM_GOODS_ST");

        Assert.Equal(108, layout.RowSize);
        Assert.Equal((0x47, 0), (layout["isAutoReplenish"].Offset, layout["isAutoReplenish"].BitOffset));
        Assert.Equal(0x36, layout["maxNum"].Offset);
        Assert.Equal(0x48, layout["maxRepositoryNum"].Offset);
    }

    [Fact]
    public void Rewriting_the_archive_unchanged_keeps_every_byte_of_its_content()
    {
        var game = TestGame.Require();
        var source = File.ReadAllBytes(game.Resolve(GamePaths.GameParam));

        var rewritten = GameParamArchive.Read(source).Write();

        Assert.Equal(Dcx.Decompress(source).Body, Dcx.Decompress(rewritten).Body);
    }

    [Fact]
    public void Item_texts_name_the_goods()
    {
        var game = TestGame.Require();

        Assert.Equal("Fire Paper", ItemTexts.Load(game, "engus", ItemTextIds.GoodsNames)[1300]);
        Assert.Equal("Papier de feu", ItemTexts.Load(game, "frafr", ItemTextIds.GoodsNames)[1300]);
    }
}
