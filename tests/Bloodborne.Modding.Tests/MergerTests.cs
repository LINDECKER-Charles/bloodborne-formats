using Bloodborne.Formats;
using Bloodborne.Modding;
using Bloodborne.Modding.Merging;
using Bloodborne.Tests;

namespace Bloodborne.Modding.Tests;

public sealed class MergerTests
{
    private const string Goods = "EquipParamGoods";
    private const int BloodVial = 1000;
    private const string StorageCap = "maxRepositoryNum";
    private const string CarryCap = "maxNum";

    private static ParamPatch Change(int row, string field, ParamOperation operation, long value) =>
        new(Goods, [new ParamFieldChange(row, field, operation, value)]);

    [Fact]
    public void Max_patches_keep_the_highest_value_and_never_lower_the_game()
    {
        var bases = GameBases.Require();
        using var temp = new TempFolder();
        var vanilla = Params.Read(bases.Find(GamePaths.GameParam)!.Read(), Goods, BloodVial, StorageCap);
        var low = Packages.Write(temp["low"], "low", [Change(BloodVial, StorageCap, ParamOperation.Max, 1)]);
        var high = Packages.Write(temp["high"], "high", [Change(BloodVial, StorageCap, ParamOperation.Max, vanilla + 50)]);

        var result = Merger.Merge([low, high], bases);

        Assert.Equal(vanilla + 50, Params.Read(result.Files[GamePaths.GameParam], Goods, BloodVial, StorageCap));
    }

    [Fact]
    public void Two_mods_on_different_fields_of_one_param_file_both_apply()
    {
        var bases = GameBases.Require();
        using var temp = new TempFolder();
        var storage = Packages.Write(temp["a"], "storage", [Change(BloodVial, StorageCap, ParamOperation.Set, 777)]);
        var carry = Packages.Write(temp["b"], "carry", [Change(BloodVial, CarryCap, ParamOperation.Set, 30)]);

        var merged = Merger.Merge([storage, carry], bases).Files[GamePaths.GameParam];

        Assert.Equal(777, Params.Read(merged, Goods, BloodVial, StorageCap));
        Assert.Equal(30, Params.Read(merged, Goods, BloodVial, CarryCap));
    }

    [Fact]
    public void Merging_onto_another_mods_gameparam_keeps_its_changes()
    {
        var game = TestGame.Require();
        using var temp = new TempFolder();
        var defs = ParamDefCatalog.Load(game);
        var archive = GameParamArchive.Read(File.ReadAllBytes(game.Resolve(GamePaths.GameParam)));
        archive.Open(Goods + ".param", defs).Find(BloodVial)!.SetInteger(CarryCap, 25);
        var otherMod = temp["other.parambnd.dcx"];
        File.WriteAllBytes(otherMod, archive.Write());
        var bases = new GameBases(game, new Dictionary<string, string> { [GamePaths.GameParam] = otherMod });
        var storage = Packages.Write(temp["a"], "storage", [Change(BloodVial, StorageCap, ParamOperation.Set, 500)]);

        var merged = Merger.Merge([storage], bases).Files[GamePaths.GameParam];

        Assert.Equal(25, Params.Read(merged, Goods, BloodVial, CarryCap));
        Assert.Equal(500, Params.Read(merged, Goods, BloodVial, StorageCap));
    }

    [Fact]
    public void Different_set_values_on_one_field_are_a_conflict()
    {
        var bases = GameBases.Require();
        using var temp = new TempFolder();
        var a = Packages.Write(temp["a"], "mod-a", [Change(BloodVial, StorageCap, ParamOperation.Set, 10)]);
        var b = Packages.Write(temp["b"], "mod-b", [Change(BloodVial, StorageCap, ParamOperation.Set, 20)]);

        var error = Assert.Throws<BbmodException>(() => Merger.Merge([a, b], bases));

        Assert.Contains("valeurs « set » différentes", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Mixed_operations_on_one_field_are_a_conflict()
    {
        var bases = GameBases.Require();
        using var temp = new TempFolder();
        var a = Packages.Write(temp["a"], "mod-a", [Change(BloodVial, StorageCap, ParamOperation.Set, 10)]);
        var b = Packages.Write(temp["b"], "mod-b", [Change(BloodVial, StorageCap, ParamOperation.Max, 20)]);

        var error = Assert.Throws<BbmodException>(() => Merger.Merge([a, b], bases));

        Assert.Contains("opérations incompatibles", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Unknown_rows_and_fields_are_reported_together()
    {
        var bases = GameBases.Require();
        using var temp = new TempFolder();
        var bad = Packages.Write(temp["a"], "bad", [
            Change(999_999_999, StorageCap, ParamOperation.Set, 1),
            Change(BloodVial, "noSuchField", ParamOperation.Set, 1),
        ]);

        var error = Assert.Throws<BbmodException>(() => Merger.Merge([bad], bases));

        Assert.Equal(2, error.Problems.Count);
    }

    [Fact]
    public void Overlapping_reservations_are_refused_before_anything_is_read()
    {
        using var temp = new TempFolder();
        var a = Packages.Write(temp["a"], "mod-a", [], Packages.Events(100, 200));
        var b = Packages.Write(temp["b"], "mod-b", [], Packages.Events(200, 300));

        var error = Assert.Throws<BbmodException>(() => Merger.Merge([a, b], new NoBases()));

        Assert.Contains("recouvrement", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_whole_file_excludes_any_other_change_to_that_file()
    {
        using var temp = new TempFolder();
        var files = new Dictionary<string, byte[]> { ["files/x.emevd.dcx"] = [1, 2, 3] };
        var a = Packages.Write(temp["a"], "mod-a", [new FilePatch("event/m99_00_00_00.emevd.dcx", "files/x.emevd.dcx")], files: files);
        var b = Packages.Write(temp["b"], "mod-b", [new EmevdPatch("event/m99_00_00_00.emevd.dcx", "files/x.emevd.dcx")], files: files);

        var error = Assert.Throws<BbmodException>(() => Merger.Merge([a, b], new NoBases()));

        Assert.Contains("exclut toute autre modification", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_whole_file_is_copied_as_is()
    {
        using var temp = new TempFolder();
        var files = new Dictionary<string, byte[]> { ["files/c9999.chrbnd.dcx"] = [9, 8, 7] };
        var package = Packages.Write(temp["a"], "chr", [new FilePatch("chr/c9999.chrbnd.dcx", "files/c9999.chrbnd.dcx")], files: files);

        var result = Merger.Merge([package], new NoBases());

        Assert.Equal([9, 8, 7], result.Files["chr/c9999.chrbnd.dcx"]);
    }

    [Fact]
    public void Packages_apply_by_order_then_id()
    {
        using var temp = new TempFolder();
        var late = Packages.Write(temp["a"], "aaa", [], order: 10);
        var early = Packages.Write(temp["b"], "zzz", [], order: -5);
        var tie = Packages.Write(temp["c"], "bbb", [], order: 10);

        Assert.Equal(["zzz", "aaa", "bbb"], Merger.Order([late, tie, early]).Select(p => p.Id));
    }

    [Fact]
    public void Event_fragments_add_their_events_and_append_to_event_0()
    {
        var bases = GameBases.Require();
        using var temp = new TempFolder();
        var common = Emevd.Read(Dcx.Decompress(bases.Find(GamePaths.CommonEvents)!.Read()).Body);
        var constructorLength = common.Find(0)!.Instructions.Count;
        var a = Packages.Write(temp["a"], "mod-a", [new EmevdPatch(GamePaths.CommonEvents, "events/common.emevd")], Packages.Events(9980, 9989),
            files: new Dictionary<string, byte[]> { ["events/common.emevd"] = Fragment(bases, 9980) });
        var b = Packages.Write(temp["b"], "mod-b", [new EmevdPatch(GamePaths.CommonEvents, "events/common.emevd")], Packages.Events(9990, 9999),
            files: new Dictionary<string, byte[]> { ["events/common.emevd"] = Fragment(bases, 9990) });

        var merged = Emevd.Read(Dcx.Decompress(Merger.Merge([a, b], bases).Files[GamePaths.CommonEvents]).Body);

        Assert.NotNull(merged.Find(9980));
        Assert.NotNull(merged.Find(9990));
        Assert.Equal(constructorLength + 2, merged.Find(0)!.Instructions.Count);
        Assert.Equal(common.Events.Count + 2, merged.Events.Count);
    }

    [Fact]
    public void An_event_outside_the_reservations_is_refused()
    {
        var bases = GameBases.Require();
        using var temp = new TempFolder();
        var package = Packages.Write(temp["a"], "mod-a", [new EmevdPatch(GamePaths.CommonEvents, "events/common.emevd")], Packages.Events(1, 2),
            files: new Dictionary<string, byte[]> { ["events/common.emevd"] = Fragment(bases, 9980) });

        var error = Assert.Throws<BbmodException>(() => Merger.Merge([package], bases));

        Assert.Contains("réservations « events »", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_event_the_game_already_has_is_refused()
    {
        var bases = GameBases.Require();
        using var temp = new TempFolder();
        var common = Emevd.Read(Dcx.Decompress(bases.Find(GamePaths.CommonEvents)!.Read()).Body);
        var taken = common.Events.First(e => e.Id != 0).Id;
        var package = Packages.Write(temp["a"], "mod-a", [new EmevdPatch(GamePaths.CommonEvents, "events/common.emevd")], Packages.Events(taken, taken),
            files: new Dictionary<string, byte[]> { ["events/common.emevd"] = Fragment(bases, taken) });

        var error = Assert.Throws<BbmodException>(() => Merger.Merge([package], bases));

        Assert.Contains("existe déjà", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void New_texts_reach_every_language_with_the_english_fallback()
    {
        var bases = GameBases.Require();
        using var temp = new TempFolder();
        var texts = new Dictionary<int, IReadOnlyDictionary<string, string>>
        {
            [10019800] = new Dictionary<string, string> { ["engus"] = "Sold", ["frafr"] = "Vendu" },
        };
        var package = Packages.Write(temp["a"], "mod-a", [new FmgPatch(TextBundle.Menu, 30, texts)],
            new Reservations([], [], [new IdRange(10019800, 10019899)]));

        var result = Merger.Merge([package], bases);

        Assert.Equal("Vendu", MenuText(result.Files["msg/frafr/menu.msgbnd.dcx"], 30, 10019800));
        Assert.Equal("Sold", MenuText(result.Files["msg/deude/menu.msgbnd.dcx"], 30, 10019800));
        var original = Fmg.Read(Table(bases.Find("msg/engus/menu.msgbnd.dcx")!.Read(), 30));
        var merged = Fmg.Read(Table(result.Files["msg/engus/menu.msgbnd.dcx"], 30));
        Assert.All(original, text => Assert.Equal(text.Value, merged[text.Key]));
    }

    [Fact]
    public void Every_language_of_the_game_gets_the_texts()
    {
        var game = TestGame.Require();
        var msg = Path.Combine(game.Root, GamePaths.DataFolder, "msg");
        var withMenus = Directory.EnumerateDirectories(msg)
            .Where(d => File.Exists(Path.Combine(d, "menu.msgbnd.dcx")))
            .Select(Path.GetFileName)
            .Order(StringComparer.Ordinal);

        Assert.Equal(withMenus, Merger.Languages.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Every_event_file_of_the_game_accepts_lines_in_its_event_0()
    {
        var bases = GameBases.Require();
        var events = Path.Combine(TestGame.Require().Root, GamePaths.DataFolder, "event");
        var paths = Directory.EnumerateFiles(events, "*.emevd.dcx")
            .Select(f => "event/" + Path.GetFileName(f))
            .Where(p => Emevd.Read(Dcx.Decompress(bases.Find(p)!.Read()).Body).Find(0) is not null)
            .ToList();
        using var temp = new TempFolder();
        var patches = new List<Patch>();
        var files = new Dictionary<string, byte[]>();
        foreach (var path in paths)
        {
            files[$"e/{patches.Count}.emevd"] = Fragment(bases, path);
            patches.Add(new EmevdPatch(path, $"e/{patches.Count}.emevd"));
        }

        var package = Packages.Write(temp["p"], "every-map", patches, files: files);

        Assert.Equal(paths.Count, Merger.Merge([package], bases).Files.Count);
        Assert.Contains(GamePaths.CommonEvents, paths);
        Assert.Contains("event/m21_00_00_00.emevd.dcx", paths);
        Assert.Contains("event/m24_01_00_00.emevd.dcx", paths);
    }

    /// <summary>A fragment made from common.emevd: event 0 with one line, and event <paramref name="id"/>.</summary>
    private static byte[] Fragment(GameBases bases, long id)
    {
        var template = Emevd.Read(Dcx.Decompress(bases.Find(GamePaths.CommonEvents)!.Read()).Body);
        var line = template.Find(0)!.Instructions[0];
        template.Events.Clear();
        template.Events.Add(new EmevdEvent(0, 0, [line]));
        template.Events.Add(new EmevdEvent(id, 0, [line]));
        return template.Write();
    }

    /// <summary>A fragment made from <paramref name="path"/> itself (linked files included): one line for event 0.</summary>
    private static byte[] Fragment(GameBases bases, string path)
    {
        var template = Emevd.Read(Dcx.Decompress(bases.Find(path)!.Read()).Body);
        var line = Emevd.Read(Dcx.Decompress(bases.Find(GamePaths.CommonEvents)!.Read()).Body).Find(0)!.Instructions[0];
        template.Events.Clear();
        template.Events.Add(new EmevdEvent(0, 0, [line]));
        return template.Write();
    }

    private static ReadOnlySpan<byte> Table(byte[] bundle, int fmg)
    {
        var archive = Bnd4Archive.Read(Dcx.Decompress(bundle).Body);
        return archive.Open(archive.FindById(fmg)).Span;
    }

    private static string MenuText(byte[] bundle, int fmg, int id) => Fmg.Read(Table(bundle, fmg))[id];

    private sealed class NoBases : IBaseFiles
    {
        public BaseFile? Find(string gamePath) => null;
    }
}
