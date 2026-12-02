using Bloodborne.Formats;
using Bloodborne.Modding.Merging;

namespace Bloodborne.Modding.Targets;

/// <summary>
/// shadPS4 (standard § 2): one overlay shared by every mod, <c>&lt;game&gt;-mods</c>. The merge writes its files there one by
/// one and records them; a file it did not write is never replaced unless adopted with <c>force</c>, which keeps a copy
/// under <c>bbmod/base</c> and puts it back once no package needs that path.
/// </summary>
public sealed class Shadps4Target(GameInstall game, TimeProvider? clock = null) : ModTarget(game?.ModsRoot ?? throw new ArgumentNullException(nameof(game)), clock)
{
    private readonly GameInstall _game = game;

    private string AdoptedRoot => Path.Combine(StateRoot, BbmodStandard.AdoptedFolder);

    protected override IBaseFiles CreateBases(bool force) =>
        new Bases(this, ReadRecord()?.Outputs.Select(o => o.Path).ToHashSet(GamePathComparer.Instance) ?? [], force);

    protected override MergeRecord Publish(MergeResult result, MergeRecord record)
    {
        var previous = ReadRecord()?.Outputs.Select(o => o.Path).ToHashSet(GamePathComparer.Instance) ?? [];
        foreach (var (path, data) in result.Files)
        {
            var target = OutputPath(path);
            if (File.Exists(target) && !previous.Contains(path) && !File.Exists(AdoptedPath(path)))
            {
                AtomicFile.Copy(target, AdoptedPath(path));
            }

            AtomicFile.WriteAllBytes(target, data);
        }

        foreach (var stale in previous.Where(p => !result.Files.ContainsKey(p)))
        {
            Release(stale);
        }

        var packages = PackagesRoot + ".new";
        if (Directory.Exists(packages))
        {
            Directory.Delete(packages, recursive: true);
        }

        foreach (var package in result.Packages)
        {
            AtomicFile.CopyTree(package.Root, Path.Combine(packages, package.Id));
        }

        if (Directory.Exists(PackagesRoot))
        {
            Directory.Delete(PackagesRoot, recursive: true);
        }

        Directory.Move(packages, PackagesRoot);
        var written = record with { Adopted = Adopted() };
        AtomicFile.WriteAllBytes(RecordPath, System.Text.Encoding.UTF8.GetBytes(written.ToJson()));
        return written;
    }

    protected override void Clear()
    {
        foreach (var output in ReadRecord()?.Outputs ?? [])
        {
            Release(output.Path);
        }

        if (Directory.Exists(StateRoot))
        {
            Directory.Delete(StateRoot, recursive: true);
        }
    }

    private string AdoptedPath(string gamePath) =>
        Path.Combine(AdoptedRoot, GamePathComparer.Normalize(gamePath).Replace('/', Path.DirectorySeparatorChar));

    /// <summary>Takes a merged file out: the adopted original goes back, or the path is left to the game.</summary>
    private void Release(string gamePath)
    {
        var target = OutputPath(gamePath);
        var adopted = AdoptedPath(gamePath);
        if (File.Exists(adopted))
        {
            File.Move(adopted, target, overwrite: true);
        }
        else if (File.Exists(target))
        {
            File.Delete(target);
        }
    }

    private List<string> Adopted() =>
        Directory.Exists(AdoptedRoot)
            ? [.. Directory.EnumerateFiles(AdoptedRoot, "*", SearchOption.AllDirectories)
                .Select(f => Path.GetRelativePath(AdoptedRoot, f).Replace('\\', '/'))
                .Order(StringComparer.OrdinalIgnoreCase)]
            : [];

    private sealed class Bases(Shadps4Target target, HashSet<string> ours, bool force) : IBaseFiles
    {
        public BaseFile? Find(string gamePath)
        {
            var path = GamePathComparer.Normalize(gamePath);
            var adopted = target.AdoptedPath(path);
            if (File.Exists(adopted))
            {
                return new BaseFile(path, "<jeu>-mods (adopté)", adopted);
            }

            var overlay = target.OutputPath(path);
            if (!ours.Contains(path) && File.Exists(overlay))
            {
                return force
                    ? new BaseFile(path, "<jeu>-mods (adopté)", overlay)
                    : throw new BbmodException($"{overlay} n'a pas été écrit par bbmod. Relancez avec --force pour le prendre comme base " +
                                               "(une copie est gardée et remise en place à la désinstallation).");
            }

            try
            {
                return new BaseFile(path, "jeu", target._game.Resolve(path));
            }
            catch (FileNotFoundException)
            {
                return null;
            }
        }
    }
}
