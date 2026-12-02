using Bloodborne.Tests;

namespace Bloodborne.Formats.Tests;

/// <summary>Writing PARAM tables back, byte for byte (skipped without a dump, see <see cref="TestGame"/>).</summary>
public class ParamWriteTests
{
    private static readonly string[] SetFields = ["refId", "bulletConsumeNum", "compTrophySedId", "isEnhance"];

    [Fact]
    public void Inserting_no_row_reproduces_every_table()
    {
        var game = TestGame.Require();
        var defs = ParamDefCatalog.Load(game);
        var archive = GameParamArchive.Read(File.ReadAllBytes(game.Resolve(GamePaths.GameParam))).Archive;

        Assert.Equal(65, archive.Entries.Count);
        foreach (var entry in archive.Entries)
        {
            var data = archive.Open(entry).ToArray();
            var layout = defs.Layout(ParamTable.ReadParamType(data));

            Assert.True(data.AsSpan().SequenceEqual(ParamTable.InsertRows(data, layout, [])), entry.Name);
        }
    }

    [Fact]
    public void Setting_fields_writes_them_and_nothing_else()
    {
        var game = TestGame.Require();
        var defs = ParamDefCatalog.Load(game);
        var archive = GameParamArchive.Read(File.ReadAllBytes(game.Resolve(GamePaths.GameParam)));
        var goods = archive.Open("EquipParamGoods.param", defs);
        var row = goods.Find(1310)!;
        var before = row.Data.ToArray();

        row.SetInteger("refId", 7210090);
        row.SetInteger("bulletConsumeNum", 1);
        row.SetInteger("compTrophySedId", -1);
        row.SetInteger("isEnhance", 0);

        Assert.Equal((7210090L, 1L, -1L, 0L),
            (row.GetInteger("refId"), row.GetInteger("bulletConsumeNum"), row.GetInteger("compTrophySedId"), row.GetInteger("isEnhance")));
        var changed = Enumerable.Range(0, before.Length).Where(i => before[i] != row.Data[i]).ToList();
        var allowed = SetFields
            .Select(name => goods.Layout[name]).SelectMany(f => Enumerable.Range(f.Offset, f.Size)).ToHashSet();
        Assert.All(changed, i => Assert.Contains(i, allowed));
        Assert.Throws<ArgumentOutOfRangeException>(() => row.SetInteger("bulletConsumeNum", 1 << 20));
    }

    [Fact]
    public void A_cloned_row_under_a_new_id_reads_back()
    {
        var game = TestGame.Require();
        var defs = ParamDefCatalog.Load(game);
        var archive = GameParamArchive.Read(File.ReadAllBytes(game.Resolve(GamePaths.GameParam)));

        foreach (var entry in archive.Archive.Entries)
        {
            var data = archive.Archive.Open(entry).ToArray();
            var layout = defs.Layout(ParamTable.ReadParamType(data));
            var source = ParamTable.Read(data, layout);
            var taken = source.Rows.Select(r => r.Id).ToHashSet();
            var clone = source.Rows[source.Rows.Count / 2];
            var lastId = source.Rows.Max(r => r.Id);
            var middleId = Enumerable.Range(clone.Id + 1, 1000).First(id => !taken.Contains(id));
            var added = new[]
            {
                new NewParamRow(middleId, clone.Data.ToArray(), "Clone"),
                new NewParamRow(lastId + 7, clone.Data.ToArray()),
            };

            var written = ParamTable.InsertRows(data, layout, added);

            var table = ParamTable.Read(written, layout);
            Assert.Equal(source.Rows.Count + 2, table.Rows.Count);
            foreach (var row in added)
            {
                Assert.True(row.Data.Span.SequenceEqual(table.Find(row.Id)!.Data), entry.Name);
            }

            var kept = table.Rows.Where(r => r.Id != middleId && r.Id != lastId + 7).ToList();
            Assert.Equal(source.Rows.Select(r => r.Id), kept.Select(r => r.Id));
            for (var i = 0; i < kept.Count; i++)
            {
                Assert.True(source.Rows[i].Data.SequenceEqual(kept[i].Data), entry.Name);
            }

            Assert.Throws<GameFileFormatException>(() => ParamTable.InsertRows(data, layout, [new NewParamRow(clone.Id, clone.Data.ToArray())]));
            Assert.Throws<GameFileFormatException>(() => ParamTable.InsertRows(data, layout, [new NewParamRow(lastId + 1, new byte[1])]));
        }
    }

    [Fact]
    public void Writing_the_game_params_with_resized_tables_round_trips()
    {
        var game = TestGame.Require();
        var defs = ParamDefCatalog.Load(game);
        var source = GameParamArchive.Read(File.ReadAllBytes(game.Resolve(GamePaths.GameParam)));
        const string tableName = "EquipParamGoods.param";
        var data = source.Archive.Open(source.Archive.Find(tableName)).ToArray();
        var layout = defs.Layout(ParamTable.ReadParamType(data));
        var clone = ParamTable.Read(data, layout).Rows[^1];
        var resized = ParamTable.InsertRows(data, layout, [new NewParamRow(clone.Id + 1, clone.Data.ToArray(), "Clone")]);

        var written = source.Write(new Dictionary<string, byte[]> { [tableName] = resized });

        var reread = GameParamArchive.Read(written);
        Assert.Equal(source.Archive.Entries.Select(e => e.Id), reread.Archive.Entries.Select(e => e.Id));
        Assert.True(resized.AsSpan().SequenceEqual(reread.Archive.Open(reread.Archive.Find(tableName)).Span));
        Assert.Equal(clone.Data.ToArray(), reread.Open(tableName, defs).Find(clone.Id + 1)!.Data.ToArray());
        foreach (var entry in source.Archive.Entries.Where(e => e.Name != tableName))
        {
            Assert.True(source.Archive.Open(entry).Span.SequenceEqual(reread.Archive.Open(reread.Archive.FindById(entry.Id)).Span), entry.Name);
        }

        var unchanged = GameParamArchive.Read(source.Write(new Dictionary<string, byte[]>()));
        Assert.Equal(source.Archive.Data, unchanged.Archive.Data);
    }
}
