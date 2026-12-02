using Bloodborne.Formats;
using Bloodborne.Modding.Merging;

namespace Bloodborne.Modding.Targets;

/// <summary>What an install, removal or refresh left: the record written (null once nothing is installed) and warnings.</summary>
public sealed record MergeReport(string OutputRoot, MergeRecord? Record, IReadOnlyList<string> Warnings);

/// <summary>A merge's health: <see cref="Problems"/> empty means the merge on disk matches what the game would load.</summary>
public sealed record MergeStatus(string OutputRoot, MergeRecord? Record, IReadOnlyList<string> Problems)
{
    public bool IsCurrent => Record is not null && Problems.Count == 0;
}

/// <summary>
/// Where packages are installed and the merge is written (standard § 2): bbport's <c>zz-bbmod</c> folder or shadPS4's
/// <c>&lt;game&gt;-mods</c>. Every change merges first, in memory, and writes only once the merge succeeded.
/// </summary>
public abstract class ModTarget
{
    protected ModTarget(string outputRoot, TimeProvider? clock = null)
    {
        OutputRoot = Path.GetFullPath(outputRoot);
        Clock = clock ?? TimeProvider.System;
    }

    public string OutputRoot { get; }

    public string StateRoot => Path.Combine(OutputRoot, BbmodStandard.StateFolder);

    public string PackagesRoot => Path.Combine(StateRoot, BbmodStandard.PackagesFolder);

    public string RecordPath => Path.Combine(StateRoot, BbmodStandard.RecordFileName);

    public string DataRoot => Path.Combine(OutputRoot, GamePaths.DataFolder);

    protected TimeProvider Clock { get; }

    public IReadOnlyList<ModPackage> InstalledPackages() =>
        Directory.Exists(PackagesRoot)
            ? [.. Directory.EnumerateDirectories(PackagesRoot).Order(StringComparer.Ordinal).Select(ModPackage.Load)]
            : [];

    public MergeRecord? ReadRecord() => MergeRecord.TryLoad(RecordPath);

    /// <summary>Installs (or replaces, same id) the package in <paramref name="packageDirectory"/> and merges again.</summary>
    public MergeReport Install(string packageDirectory, bool force = false)
    {
        var incoming = ModPackage.Load(packageDirectory);
        Prepare();
        return Apply([.. InstalledPackages().Where(p => p.Id != incoming.Id), incoming], force);
    }

    /// <summary>Uninstalls a package and merges the others again; the last one out removes the merge.</summary>
    public MergeReport Remove(string id, bool force = false)
    {
        Prepare();
        var installed = InstalledPackages();
        if (installed.All(p => p.Id != id))
        {
            throw new BbmodException($"Le paquet « {id} » n'est pas installé dans {OutputRoot}.");
        }

        var remaining = installed.Where(p => p.Id != id).ToList();
        if (remaining.Count > 0)
        {
            return Apply(remaining, force);
        }

        Clear();
        return new MergeReport(OutputRoot, null, []);
    }

    /// <summary>Merges the installed packages again, on the current bases (after <see cref="Status"/> found a stale merge).</summary>
    public MergeReport Refresh(bool force = false)
    {
        Prepare();
        return Apply(InstalledPackages(), force);
    }

    public MergeStatus Status()
    {
        var record = ReadRecord();
        if (record is null)
        {
            return new MergeStatus(OutputRoot, null, [.. InterruptedChanges()]);
        }

        var problems = new List<string>();
        var bases = CreateBases(force: false);
        foreach (var recorded in record.Bases)
        {
            var current = bases.Find(recorded.Path);
            if (current is null)
            {
                problems.Add($"{recorded.Path} : sa base ({recorded.Provider}) a disparu. Refusionner.");
            }
            else if (AtomicFile.Sha256(current.Read()) != recorded.Sha256 || current.Provider != recorded.Provider)
            {
                problems.Add($"{recorded.Path} : sa base a changé ({recorded.Provider} → {current.Provider}). Refusionner.");
            }
        }

        foreach (var output in record.Outputs)
        {
            var path = OutputPath(output.Path);
            if (!File.Exists(path) || AtomicFile.Sha256(File.ReadAllBytes(path)) != output.Sha256)
            {
                problems.Add($"{output.Path} : le fichier fusionné a été modifié ou supprimé. Refusionner.");
            }
        }

        problems.AddRange(LoadProblems(record));
        problems.AddRange(InterruptedChanges());
        return new MergeStatus(OutputRoot, record, problems);
    }

    /// <summary>The bases of this target, without the merge itself.</summary>
    protected abstract IBaseFiles CreateBases(bool force);

    /// <summary>Writes the merge, the packages and <paramref name="record"/> (completed); called only after a successful merge.</summary>
    /// <returns>The record as written.</returns>
    protected abstract MergeRecord Publish(MergeResult result, MergeRecord record);

    /// <summary>Removes everything the merge wrote.</summary>
    protected abstract void Clear();

    /// <summary>Completes or undoes a change a crash interrupted; called before any change.</summary>
    protected virtual void Recover()
    {
    }

    /// <summary>Traces of an interrupted change, reported by <see cref="Status"/> (which changes nothing).</summary>
    protected virtual IEnumerable<string> InterruptedChanges() => [];

    /// <summary>What would keep the game from loading the merge as recorded (load order, switches).</summary>
    protected virtual IEnumerable<string> LoadProblems(MergeRecord record) => [];

    protected virtual IReadOnlyList<string> Warnings(MergeResult result) => [];

    protected string OutputPath(string gamePath) =>
        Path.Combine(DataRoot, GamePathComparer.Normalize(gamePath).Replace('/', Path.DirectorySeparatorChar));

    /// <summary>A merge written by a newer standard has packages this merger may not understand: never overwrite it.</summary>
    protected void GuardOwnership()
    {
        var record = ReadRecord();
        if (record is not null && record.Standard > BbmodStandard.Version)
        {
            throw new BbmodException($"{OutputRoot} a été fusionné selon la version {record.Standard} du standard bbmod ; cet outil " +
                                     $"connaît la version {BbmodStandard.Version} : mettez-le à jour.");
        }
    }

    /// <summary>Before any change: settle an interrupted one (so the installed packages are read whole), then check ownership.</summary>
    private void Prepare()
    {
        Recover();
        GuardOwnership();
    }

    private MergeReport Apply(IReadOnlyList<ModPackage> packages, bool force)
    {
        var result = Merger.Merge(packages, CreateBases(force));
        var written = Publish(result, MergeRecord.Create(result, Clock));
        return new MergeReport(OutputRoot, written, Warnings(result));
    }
}
