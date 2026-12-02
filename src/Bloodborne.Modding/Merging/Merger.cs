using Bloodborne.Formats;

namespace Bloodborne.Modding.Merging;

/// <summary>One patch of one package aimed at one game file (a graft once per carrier, a text once per language).</summary>
internal sealed record Contribution(ModPackage Package, Patch Patch, Carrier? Carrier = null, string? Language = null);

/// <summary>Every merged file by game path, and the base each was built on.</summary>
public sealed record MergeResult(IReadOnlyDictionary<string, byte[]> Files, IReadOnlyList<BaseFile> Bases, IReadOnlyList<ModPackage> Packages);

/// <summary>
/// The merger (standard § 6): applies every package's patches on the bases, in package order, all in memory. Nothing is
/// written here; a conflict anywhere fails the whole merge with every problem found.
/// </summary>
public static class Merger
{
    /// <summary>Language folders of <c>msg/</c> that hold text bundles.</summary>
    public static IReadOnlyList<string> Languages { get; } =
    [
        "dandk", "deude", "enggb", "engus", "finfi", "frafr", "itait", "japanese", "jpnjp", "korkr", "nldnl",
        "norno", "polpl", "porbr", "porpt", "rusru", "spaar", "spaes", "swese", "turtr", "zhocn", "zhotw",
    ];

    /// <summary>Application order: <c>order</c>, then <c>id</c>.</summary>
    public static IReadOnlyList<ModPackage> Order(IEnumerable<ModPackage> packages) =>
        [.. packages.OrderBy(p => p.Manifest.Order).ThenBy(p => p.Id, StringComparer.Ordinal)];

    public static MergeResult Merge(IReadOnlyCollection<ModPackage> packages, IBaseFiles bases)
    {
        ArgumentNullException.ThrowIfNull(packages);
        ArgumentNullException.ThrowIfNull(bases);
        var ordered = Order(packages);
        Validate(ordered);
        var work = Collect(ordered, bases);
        var files = new Dictionary<string, byte[]>(GamePathComparer.Instance);
        var used = new List<BaseFile>();
        var problems = new List<string>();
        var fragments = new GraftCache();
        ParamDefCatalog? defs = null;
        foreach (var (path, contributions) in work.OrderBy(w => w.Key, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                if (contributions is [{ Patch: FilePatch file } only])
                {
                    files[path] = only.Package.ReadFile(file.Source);
                    if (bases.Find(path) is { } replaced)
                    {
                        used.Add(replaced);
                    }

                    continue;
                }

                var baseFile = bases.Find(path) ?? throw new BbmodException($"{path} : fichier absent du jeu ({Owners(contributions)}).");
                used.Add(baseFile);
                var data = baseFile.Read();
                files[path] = contributions[0].Patch switch
                {
                    ParamPatch => ParamMerge.Apply(data, contributions, defs ??= LoadDefs(bases, used)),
                    EmevdPatch => EmevdMerge.Apply(path, data, contributions),
                    EsdPatch => EsdMerge.Apply(path, data, contributions, fragments),
                    FmgPatch => FmgMerge.Apply(path, contributions[0].Language!, data, contributions),
                    _ => throw new InvalidOperationException($"Unexpected patch kind on {path}."),
                };
            }
            catch (Exception error) when (error is BbmodException or GameFileFormatException)
            {
                problems.AddRange(error is BbmodException bbmod ? bbmod.Problems : [$"{path} : {error.Message}"]);
            }
        }

        // A fragment refused once per carrier script would repeat the same message: each is reported once.
        return problems.Count == 0 ? new MergeResult(files, used, ordered) : throw new BbmodException([.. problems.Distinct(StringComparer.Ordinal)]);
    }

    /// <summary>Package-level rules: unique ids, disjoint reservations.</summary>
    private static void Validate(IReadOnlyList<ModPackage> packages)
    {
        var problems = packages.GroupBy(p => p.Id, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .Select(g => $"Deux paquets portent l'id « {g.Key} ».")
            .ToList();
        for (var i = 0; i < packages.Count; i++)
        {
            for (var j = i + 1; j < packages.Count; j++)
            {
                problems.AddRange(
                    from a in packages[i].Manifest.Reserves.All()
                    from b in packages[j].Manifest.Reserves.All()
                    where a.Kind == b.Kind && a.Range.Overlaps(b.Range)
                    select $"Réservations « {a.Kind} » en recouvrement : {packages[i].Id} ({a.Range}) et {packages[j].Id} ({b.Range}).");
            }
        }

        if (problems.Count > 0)
        {
            throw new BbmodException(problems);
        }
    }

    private static Dictionary<string, List<Contribution>> Collect(IReadOnlyList<ModPackage> packages, IBaseFiles bases)
    {
        var work = new Dictionary<string, List<Contribution>>(GamePathComparer.Instance);
        var problems = new List<string>();
        void Add(string path, Contribution contribution)
        {
            var key = GamePathComparer.Normalize(path);
            if (!work.TryGetValue(key, out var list))
            {
                work[key] = list = [];
            }

            list.Add(contribution);
        }

        foreach (var package in packages)
        {
            foreach (var patch in package.Manifest.Patches)
            {
                switch (patch)
                {
                    case ParamPatch:
                        Add(GamePaths.GameParam, new Contribution(package, patch));
                        break;
                    case EmevdPatch emevd when emevd.GamePath.StartsWith("event/", StringComparison.OrdinalIgnoreCase) &&
                                               emevd.GamePath.EndsWith(".emevd.dcx", StringComparison.OrdinalIgnoreCase):
                        Add(emevd.GamePath, new Contribution(package, patch));
                        break;
                    case EmevdPatch emevd:
                        problems.Add($"{package.Id} : « {emevd.GamePath} » n'est pas un fichier event/*.emevd.dcx.");
                        break;
                    case EsdPatch esd:
                        try
                        {
                            foreach (var carrier in CarrierCatalog.Resolve(esd.Carriers))
                            {
                                Add(carrier.Bundle, new Contribution(package, patch, carrier));
                            }
                        }
                        catch (BbmodException error)
                        {
                            problems.Add($"{package.Id} : {error.Message}");
                        }

                        break;
                    case FmgPatch fmg:
                        var bundle = fmg.Bundle.ToString().ToLowerInvariant();
                        foreach (var language in Languages)
                        {
                            var path = $"msg/{language}/{bundle}.msgbnd.dcx";
                            if (bases.Find(path) is not null)
                            {
                                Add(path, new Contribution(package, patch, Language: language));
                            }
                        }

                        break;
                    case FilePatch file:
                        Add(file.GamePath, new Contribution(package, patch));
                        break;
                }
            }
        }

        foreach (var (path, contributions) in work)
        {
            if (contributions.Count > 1 && contributions.Any(c => c.Patch is FilePatch))
            {
                problems.Add($"{path} : {Owners(contributions)} le modifient, mais un fichier entier (« file ») exclut toute autre modification.");
            }

            var duplicates = contributions.Where(c => c.Patch is EsdPatch)
                .GroupBy(c => (c.Package.Id, ((EsdPatch)c.Patch).Fragment, c.Carrier!.Script))
                .Where(g => g.Count() > 1)
                .Select(g => $"{g.Key.Id} : la greffe {g.Key.Fragment} vise deux fois {g.Key.Script}.");
            problems.AddRange(duplicates);
        }

        return problems.Count == 0 ? work : throw new BbmodException(problems);
    }

    private static ParamDefCatalog LoadDefs(IBaseFiles bases, List<BaseFile> used)
    {
        var defs = bases.Find(GamePaths.ParamDefs) ?? throw new BbmodException($"{GamePaths.ParamDefs} introuvable : PARAMDEF du jeu nécessaires.");
        used.Add(defs);
        return ParamDefCatalog.Read(defs.Read());
    }

    private static string Owners(IEnumerable<Contribution> contributions) =>
        string.Join(", ", contributions.Select(c => c.Package.Id).Distinct());
}
