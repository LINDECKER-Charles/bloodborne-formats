using Bloodborne.Formats;

namespace Bloodborne.Modding.Merging;

/// <summary>Standard § 4.3: grafts hooked into the carriers' scripts of one talk bundle.</summary>
internal static class EsdMerge
{
    public static byte[] Apply(string gamePath, byte[] baseData, IReadOnlyList<Contribution> contributions, GraftCache fragments)
    {
        var container = Dcx.Decompress(baseData);
        var archive = Bnd4Archive.Read(container.Body);
        var problems = new List<string>();
        var replacements = new Dictionary<int, byte[]>();
        foreach (var script in contributions.GroupBy(c => c.Carrier!.Script, StringComparer.OrdinalIgnoreCase))
        {
            var carrier = script.First().Carrier!;
            try
            {
                var entry = archive.Find(carrier.Script);
                var esd = EsdScript.Read(archive.Open(entry).Span);
                if (CarrierCatalog.CheckShape(esd, carrier) is { } shape)
                {
                    problems.Add($"{gamePath} : {shape}");
                    continue;
                }

                var machine = esd.FindMachine(carrier.Machine)!;
                var hook = machine.FindState(Carrier.HookState)!;
                var inserted = script.SelectMany(c => fragments.Get(c.Package, ((EsdPatch)c.Patch).Fragment).CopyInto(esd, machine, hook)).ToList();
                hook.Conditions.InsertRange(0, inserted);
                replacements[entry.Id] = esd.Write();
            }
            catch (Exception error) when (error is BbmodException or GameFileFormatException)
            {
                problems.AddRange(error is BbmodException bbmod ? bbmod.Problems : [$"{gamePath} / {carrier.Script} : {error.Message}"]);
            }
        }

        return problems.Count == 0 ? Dcx.Compress(container.Header, archive.Rebuild(replacements)) : throw new BbmodException(problems);
    }
}

/// <summary>Each package's fragments, parsed and validated once for all the carriers they go to.</summary>
internal sealed class GraftCache
{
    private readonly Dictionary<(string Package, string Fragment), GraftFragment> _fragments = [];

    public GraftFragment Get(ModPackage package, string fragment)
    {
        var key = (package.Id, fragment);
        if (!_fragments.TryGetValue(key, out var parsed))
        {
            try
            {
                parsed = GraftFragment.Parse($"{package.Id} : {fragment}", EmevdMerge.Unwrap(package.ReadFile(fragment)));
            }
            catch (GameFileFormatException error)
            {
                throw new BbmodException($"{package.Id} : fragment {fragment} illisible : {error.Message}", error);
            }

            _fragments[key] = parsed;
        }

        return parsed;
    }
}
