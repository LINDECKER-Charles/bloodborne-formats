using System.Text.Json;
using Bloodborne.Formats;
using Bloodborne.Modding;
using Bloodborne.Modding.Targets;
using Bloodborne.Tests;

namespace Bloodborne.Modding.Tests;

/// <summary>
/// Installs into throwaway folders only: a copy of the few game files the merge reads, a fake bbport and its mods folder.
/// Never the user's bbport nor the dump's <c>-mods</c> overlay.
/// </summary>
public sealed class TargetTests : IDisposable
{
    private const string Goods = "EquipParamGoods";
    private const int BloodVial = 1000;
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Bbport_install_writes_the_merge_folder_and_its_record()
    {
        var (target, _) = Bbport();
        var package = StorageMod("storage", 900);

        var report = target.Install(package);

        Assert.Equal(900, Params.Read(File.ReadAllBytes(Merged(target, GamePaths.GameParam)), Goods, BloodVial, "maxRepositoryNum"));
        Assert.Equal(["storage"], report.Record!.Packages.Select(p => p.Id));
        Assert.True(File.Exists(Path.Combine(target.PackagesRoot, "storage", BbmodStandard.ManifestFileName)));
        Assert.True(target.Status().IsCurrent);
    }

    [Fact]
    public void Bbport_merges_on_an_ordinary_mod_loaded_before_it()
    {
        var (target, mods) = Bbport();
        var game = MiniGame();
        var defs = ParamDefCatalog.Load(game);
        var archive = GameParamArchive.Read(File.ReadAllBytes(game.Resolve(GamePaths.GameParam)));
        archive.Open(Goods + ".param", defs).Find(BloodVial)!.SetInteger("maxNum", 25);
        WriteGameFile(Path.Combine(mods, "AutoRefill", GamePaths.DataFolder), GamePaths.GameParam, archive.Write());

        var report = target.Install(StorageMod("storage", 900));

        var merged = File.ReadAllBytes(Merged(target, GamePaths.GameParam));
        Assert.Equal(25, Params.Read(merged, Goods, BloodVial, "maxNum"));
        Assert.Equal(900, Params.Read(merged, Goods, BloodVial, "maxRepositoryNum"));
        Assert.Contains(report.Record!.Bases, b => b.Path == GamePaths.GameParam && b.Provider == "AutoRefill");
    }

    [Fact]
    public void Bbport_refuses_a_mod_loaded_after_it_that_would_undo_the_merge()
    {
        var (target, mods) = Bbport();
        WriteGameFile(Path.Combine(mods, "zzz-late", GamePaths.DataFolder), GamePaths.GameParam, [0]);

        var error = Assert.Throws<BbmodException>(() => target.Install(StorageMod("storage", 900)));

        Assert.Contains("zzz-late", error.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(target.OutputRoot));
    }

    [Fact]
    public void Bbport_status_sees_a_changed_base_and_a_disabled_merge()
    {
        var (target, mods) = Bbport();
        target.Install(StorageMod("storage", 900));
        WriteGameFile(Path.Combine(mods, "AutoRefill", GamePaths.DataFolder), GamePaths.GameParam,
            File.ReadAllBytes(MiniGame().Resolve(GamePaths.GameParam)));
        File.WriteAllText(Path.Combine(BbportDir, "mods.json"),
            JsonSerializer.Serialize(new { order = Array.Empty<string>(), disabled = new[] { BbmodStandard.BbportFolderName } }));

        var status = target.Status();

        Assert.False(status.IsCurrent);
        Assert.Contains(status.Problems, p => p.Contains("sa base a changé", StringComparison.Ordinal));
        Assert.Contains(status.Problems, p => p.Contains("désactivé", StringComparison.Ordinal));
    }

    [Fact]
    public void Bbport_removing_the_last_package_removes_the_merge()
    {
        var (target, _) = Bbport();
        target.Install(StorageMod("storage", 900));

        target.Remove("storage");

        Assert.False(Directory.Exists(target.OutputRoot));
        Assert.Null(target.Status().Record);
    }

    [Fact]
    public void Bbport_never_deletes_a_folder_it_did_not_write()
    {
        var (target, _) = Bbport();
        WriteGameFile(Path.Combine(target.OutputRoot, GamePaths.DataFolder), "param/x.txt", [1]);

        Assert.Throws<BbmodException>(() => target.Install(StorageMod("storage", 900)));
        Assert.True(File.Exists(Path.Combine(target.OutputRoot, GamePaths.DataFolder, "param", "x.txt")));
    }

    [Fact]
    public void A_failed_merge_leaves_the_previous_one_untouched()
    {
        var (target, _) = Bbport();
        target.Install(StorageMod("storage", 900));
        var before = File.ReadAllBytes(Merged(target, GamePaths.GameParam));

        Assert.Throws<BbmodException>(() => target.Install(StorageMod("rival", 950, ParamOperation.Set)));

        Assert.Equal(before, File.ReadAllBytes(Merged(target, GamePaths.GameParam)));
        Assert.Equal(["storage"], target.InstalledPackages().Select(p => p.Id));
    }

    [Fact]
    public void An_interrupted_swap_hides_from_bbport_and_is_rolled_back_by_the_next_change()
    {
        var (target, mods) = Bbport();
        target.Install(StorageMod("storage", 900));
        var old = Path.Combine(mods, $".{BbmodStandard.BbportFolderName}.old");
        Directory.Move(target.DataRoot, Path.Combine(target.OutputRoot, GamePaths.DataFolder + ".retired"));
        Directory.Move(target.OutputRoot, old);

        Assert.DoesNotContain(BbportMods.Load(mods, Path.Combine(BbportDir, "mods.json")).Selected, n => n.StartsWith('.'));
        Assert.NotEmpty(target.Status().Problems);

        var report = target.Install(StorageMod("carry", 30, field: "maxNum"));

        Assert.Equal(["carry", "storage"], report.Record!.Packages.Select(p => p.Id).Order(StringComparer.Ordinal));
        Assert.False(Directory.Exists(old));
        Assert.True(target.Status().IsCurrent);
    }

    [Fact]
    public void A_merge_moved_in_but_not_yet_active_is_activated_by_the_next_change()
    {
        var (target, _) = Bbport();
        target.Install(StorageMod("storage", 900));
        Directory.Move(target.DataRoot, Path.Combine(target.OutputRoot, GamePaths.DataFolder + ".pending"));
        Assert.False(target.Status().IsCurrent);

        target.Refresh();

        Assert.True(File.Exists(Merged(target, GamePaths.GameParam)));
        Assert.True(target.Status().IsCurrent);
    }

    [Fact]
    public void Bbport_reads_mods_json_order_and_disabled_list()
    {
        var mods = Path.Combine(_temp.Path, "mods");
        foreach (var name in new[] { "b", "A", "_c", "notes" })
        {
            Directory.CreateDirectory(Path.Combine(mods, name, name == "notes" ? "readme" : GamePaths.DataFolder));
        }

        var config = Path.Combine(_temp.Path, "mods.json");
        Assert.Equal(["_c", "A", "b"], BbportMods.Load(mods, config).Selected);

        File.WriteAllText(config, """{ "order": ["b", "missing"], "disabled": ["_c"] }""");
        Assert.Equal(["b", "A"], BbportMods.Load(mods, config).Selected);
    }

    [Fact]
    public void Shadps4_adopts_a_foreign_file_only_when_forced_and_restores_it()
    {
        var game = MiniGame();
        var target = new Shadps4Target(game);
        var foreign = File.ReadAllBytes(game.Resolve(GamePaths.GameParam));
        WriteGameFile(Path.Combine(game.ModsRoot, GamePaths.DataFolder), GamePaths.GameParam, foreign);
        var package = StorageMod("storage", 900);

        Assert.Throws<BbmodException>(() => target.Install(package));
        var report = target.Install(package, force: true);
        Assert.Equal([GamePaths.GameParam], report.Record!.Adopted);
        Assert.True(target.Status().IsCurrent);

        target.Remove("storage");
        Assert.Equal(foreign, File.ReadAllBytes(Path.Combine(game.ModsRoot, GamePaths.DataFolder, GamePaths.GameParam)));
        Assert.False(Directory.Exists(target.StateRoot));
    }

    [Fact]
    public void Shadps4_removing_a_package_deletes_the_files_it_alone_needed()
    {
        var game = MiniGame();
        var target = new Shadps4Target(game);
        target.Install(StorageMod("storage", 900));
        var output = Path.Combine(game.ModsRoot, GamePaths.DataFolder, GamePaths.GameParam);
        Assert.True(File.Exists(output));

        target.Remove("storage");

        Assert.False(File.Exists(output));
    }

    [Fact]
    public void Shadps4_status_sees_a_merged_file_left_unwritten_and_refresh_writes_it()
    {
        var game = MiniGame();
        var target = new Shadps4Target(game);
        target.Install(StorageMod("storage", 900));
        var output = Path.Combine(game.ModsRoot, GamePaths.DataFolder, GamePaths.GameParam);
        File.Delete(output);
        Assert.False(target.Status().IsCurrent);

        target.Refresh();

        Assert.True(File.Exists(output));
        Assert.True(target.Status().IsCurrent);
    }

    [Fact]
    public void Shadps4_packages_caught_mid_swap_are_restored_by_the_next_change()
    {
        var game = MiniGame();
        var target = new Shadps4Target(game);
        target.Install(StorageMod("storage", 900));
        Directory.Move(target.PackagesRoot, target.PackagesRoot + ".new");
        Assert.NotEmpty(target.Status().Problems);

        var report = target.Install(StorageMod("carry", 30, field: "maxNum"));

        Assert.Equal(["carry", "storage"], report.Record!.Packages.Select(p => p.Id).Order(StringComparer.Ordinal));
        Assert.True(target.Status().IsCurrent);
    }

    private string BbportDir => Path.Combine(_temp.Path, "bbport");

    private (BbportTarget Target, string Mods) Bbport()
    {
        var mods = Path.Combine(_temp.Path, "mods");
        Directory.CreateDirectory(BbportDir);
        Directory.CreateDirectory(mods);
        return (new BbportTarget(BbportDir, mods, MiniGame()), mods);
    }

    /// <summary>A game folder holding only the files these tests merge, copied from the dump once per test.</summary>
    private GameInstall MiniGame()
    {
        var root = Path.Combine(_temp.Path, "game");
        if (!Directory.Exists(root))
        {
            var game = TestGame.Require();
            foreach (var path in new[] { GamePaths.GameParam, GamePaths.ParamDefs })
            {
                WriteGameFile(Path.Combine(root, GamePaths.DataFolder), path, File.ReadAllBytes(game.Resolve(path)));
            }
        }

        return GameInstall.Open(root);
    }

    private string StorageMod(string id, long value, ParamOperation operation = ParamOperation.Max, string field = "maxRepositoryNum")
    {
        var folder = Path.Combine(_temp.Path, "packages", id);
        Packages.Write(folder, id, [new ParamPatch(Goods, [new ParamFieldChange(BloodVial, field, operation, value)])]);
        return folder;
    }

    private static string Merged(BbportTarget target, string gamePath) =>
        Path.Combine(target.DataRoot, gamePath.Replace('/', Path.DirectorySeparatorChar));

    private static void WriteGameFile(string dvdroot, string gamePath, byte[] data)
    {
        var path = Path.Combine(dvdroot, gamePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, data);
    }
}
