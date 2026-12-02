using Bloodborne.Formats;
using Bloodborne.Modding.Merging;

namespace Bloodborne.Modding.Targets;

/// <summary>
/// bbport (standard § 2): the merge is the mod folder <c>&lt;mods&gt;/zz-bbmod</c>, replaced as a whole on each change.
/// Bases follow bbport's stack: dump, generated layers, <c>&lt;game&gt;-mods</c>, then the enabled mods loaded before the
/// merge. <c>mods.json</c> and every other folder are only read.
/// </summary>
public sealed class BbportTarget : ModTarget
{
    /// <summary>Layers bbport generates under <c>out/</c> at each start, below every mod (run.py, in this order).</summary>
    public static IReadOnlyList<string> GeneratedLayers { get; } = ["quit_text", "rebirth", "bbsc_items", "hud_layout", "fov"];

    private readonly string _bbportDir;
    private readonly string _modsDir;
    private readonly GameInstall _game;

    public BbportTarget(string bbportDir, string modsDir, GameInstall game, TimeProvider? clock = null)
        : base(Path.Combine(modsDir, BbmodStandard.BbportFolderName), clock)
    {
        ArgumentNullException.ThrowIfNull(game);
        _bbportDir = Path.GetFullPath(bbportDir);
        _modsDir = Path.GetFullPath(modsDir);
        _game = game;
    }

    /// <summary>The merge's data while it is written, under a name that makes no mod for bbport.</summary>
    private const string PendingData = GamePaths.DataFolder + ".pending";

    /// <summary>The previous merge's data while it is replaced or removed.</summary>
    private const string RetiredData = GamePaths.DataFolder + ".retired";

    private string ConfigPath => Path.Combine(_bbportDir, "mods.json");

    protected override IBaseFiles CreateBases(bool force)
    {
        var mods = LoadMods();
        var before = mods.Selected.TakeWhile(n => n != BbmodStandard.BbportFolderName).ToList();
        return new Bases(this, mods, before);
    }

    protected override IEnumerable<string> LoadProblems(MergeRecord record)
    {
        var mods = LoadMods();
        if (!mods.Selected.Contains(BbmodStandard.BbportFolderName))
        {
            yield return $"{BbmodStandard.BbportFolderName} est désactivé dans « Mods & patches » de bbport : aucun mod bbmod n'est chargé.";
        }

        foreach (var problem in Overriders(mods, record.Outputs.Select(o => o.Path)))
        {
            yield return problem;
        }
    }

    protected override MergeRecord Publish(MergeResult result, MergeRecord record)
    {
        var overriders = Overriders(LoadMods(), result.Files.Keys).ToList();
        if (overriders.Count > 0)
        {
            throw new BbmodException(overriders);
        }

        var staging = Sibling("merging");
        DeleteIfExists(staging);
        try
        {
            foreach (var (path, data) in result.Files)
            {
                AtomicFile.WriteAllBytes(Path.Combine(staging, PendingData, path.Replace('/', Path.DirectorySeparatorChar)), data);
            }

            foreach (var package in result.Packages)
            {
                AtomicFile.CopyTree(package.Root, Path.Combine(staging, BbmodStandard.StateFolder, BbmodStandard.PackagesFolder, package.Id));
            }

            AtomicFile.WriteAllBytes(Path.Combine(staging, BbmodStandard.StateFolder, BbmodStandard.RecordFileName),
                System.Text.Encoding.UTF8.GetBytes(record.ToJson()));
            AtomicFile.WriteAllBytes(Path.Combine(staging, "LISEZMOI.txt"), System.Text.Encoding.UTF8.GetBytes(Readme(record)));
            Swap(staging);
            return record;
        }
        finally
        {
            DeleteIfExists(staging);
        }
    }

    protected override void Clear()
    {
        Retire(OutputRoot);
        DeleteIfExists(OutputRoot);
    }

    /// <summary>Finishes or rolls back a change that was interrupted, so that bbport sees one whole merge or none.</summary>
    protected override void Recover()
    {
        DeleteIfExists(Sibling("merging"));
        var old = Sibling("old");
        if (Directory.Exists(OutputRoot))
        {
            Activate(OutputRoot, PendingData);
            Activate(OutputRoot, RetiredData);
            DeleteIfExists(old);
        }
        else if (Directory.Exists(old))
        {
            Directory.Move(old, OutputRoot);
            Activate(OutputRoot, RetiredData);
        }

        GuardForeignFolder();
    }

    protected override IEnumerable<string> InterruptedChanges() =>
        new[] { Sibling("merging"), Sibling("old"), Path.Combine(OutputRoot, PendingData), Path.Combine(OutputRoot, RetiredData) }
            .Where(Directory.Exists)
            .Select(path => $"{path} : changement interrompu. Relancer l'installation ou « refresh » le termine.");

    private BbportMods LoadMods() => BbportMods.Load(_modsDir, ConfigPath, alsoAvailable: BbmodStandard.BbportFolderName);

    /// <summary>Mods loaded after the merge that ship one of its files: they would silently undo it.</summary>
    private static IEnumerable<string> Overriders(BbportMods mods, IEnumerable<string> outputs)
    {
        var after = mods.Selected.SkipWhile(n => n != BbmodStandard.BbportFolderName).Skip(1).ToList();
        var paths = outputs.ToList();
        return from mod in after
               from path in paths
               where mods.FileOf(mod, path) is not null
               select $"{mod} est chargé après {BbmodStandard.BbportFolderName} et remplace {path} : placez " +
                      $"{BbmodStandard.BbportFolderName} en dernier dans « Mods & patches », ou retirez {mod}.";
    }

    /// <summary>Never delete a folder named like ours that no bbmod merge wrote.</summary>
    private void GuardForeignFolder()
    {
        if (Directory.Exists(OutputRoot) && !File.Exists(RecordPath))
        {
            throw new BbmodException($"{OutputRoot} existe mais n'est pas une fusion bbmod (pas de {BbmodStandard.StateFolder}/" +
                                     $"{BbmodStandard.RecordFileName}) : renommez ou déplacez ce dossier.");
        }
    }

    /// <summary>
    /// Replaces the merge so that, whatever step a crash interrupts, bbport loads the old merge, the new one, or none:
    /// a folder only becomes a mod for bbport once its data folder is named <c>dvdroot_ps4</c>, and only the merge's
    /// own folder ever gets that name. <see cref="Recover"/> completes or undoes an interrupted swap.
    /// </summary>
    private void Swap(string staging)
    {
        var old = Sibling("old");
        DeleteIfExists(old);
        if (Directory.Exists(OutputRoot))
        {
            Retire(OutputRoot);
            Directory.Move(OutputRoot, old);
        }

        Directory.Move(staging, OutputRoot);
        Activate(OutputRoot, PendingData);
        DeleteIfExists(old);
    }

    /// <summary><c>.zz-bbmod.merging</c>, <c>.zz-bbmod.old</c>: beside the merge, on the same volume, never a mod for bbport.</summary>
    private string Sibling(string role) =>
        Path.Combine(Path.GetDirectoryName(OutputRoot)!, $".{BbmodStandard.BbportFolderName}.{role}");

    private static void Retire(string merge)
    {
        var data = Path.Combine(merge, GamePaths.DataFolder);
        if (Directory.Exists(data))
        {
            Directory.Move(data, Path.Combine(merge, RetiredData));
        }
    }

    /// <summary>Gives <paramref name="name"/> its bbport name back, unless the merge already has an active data folder.</summary>
    private static void Activate(string merge, string name)
    {
        var data = Path.Combine(merge, GamePaths.DataFolder);
        var inactive = Path.Combine(merge, name);
        if (!Directory.Exists(inactive))
        {
            return;
        }

        if (Directory.Exists(data))
        {
            Directory.Delete(inactive, recursive: true);
        }
        else
        {
            Directory.Move(inactive, data);
        }
    }

    private static void DeleteIfExists(string directory)
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string Readme(MergeRecord record) =>
        string.Join("\r\n",
        [
            "zz-bbmod : fusion des mods Bloodborne au standard bbmod (docs/bbmod/STANDARD.md).",
            "Ne modifiez pas ce dossier à la main : chaque outil de mod bbmod le réécrit à l'installation et à la désinstallation.",
            "Gardez-le en dernier dans « Mods & patches ». Le désactiver coupe tous les mods ci-dessous.",
            "",
            "Mods fusionnés :",
            .. record.Packages.Select(p => $"  {p.Id} {p.Version}"),
            "",
            "Fichiers du jeu fusionnés :",
            .. record.Outputs.Select(o => $"  {o.Path}"),
            "",
        ]);

    private sealed class Bases(BbportTarget target, BbportMods mods, IReadOnlyList<string> before) : IBaseFiles
    {
        public BaseFile? Find(string gamePath)
        {
            var path = GamePathComparer.Normalize(gamePath);
            var relative = path.Replace('/', Path.DirectorySeparatorChar);
            BaseFile? found = null;
            try
            {
                found = new BaseFile(path, "jeu", target._game.Resolve(path));
            }
            catch (FileNotFoundException)
            {
            }

            foreach (var layer in GeneratedLayers)
            {
                var file = Path.Combine(target._bbportDir, "out", layer, GamePaths.DataFolder, relative);
                if (File.Exists(file))
                {
                    found = new BaseFile(path, $"bbport/{layer}", file);
                }
            }

            var legacy = Path.Combine(target._game.ModsRoot, GamePaths.DataFolder, relative);
            if (File.Exists(legacy))
            {
                found = new BaseFile(path, Path.GetFileName(target._game.ModsRoot), legacy);
            }

            foreach (var mod in before)
            {
                if (mods.FileOf(mod, path) is { } file)
                {
                    found = new BaseFile(path, mod, file);
                }
            }

            return found;
        }
    }
}
