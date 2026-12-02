using Bloodborne.Formats;

namespace Bloodborne.Modding.Merging;

/// <summary>Standard § 4.4: new texts in the FMGs of one language's text bundle.</summary>
internal static class FmgMerge
{
    public static byte[] Apply(string gamePath, string language, byte[] baseData, IReadOnlyList<Contribution> contributions)
    {
        var container = Dcx.Decompress(baseData);
        var archive = Bnd4Archive.Read(container.Body);
        var problems = new List<string>();
        var replacements = new Dictionary<int, byte[]>();
        foreach (var table in contributions.GroupBy(c => ((FmgPatch)c.Patch).Fmg))
        {
            Bnd4Entry entry;
            try
            {
                entry = archive.FindById(table.Key);
            }
            catch (GameFileFormatException)
            {
                problems.Add($"{gamePath} : pas de FMG {table.Key}.");
                continue;
            }

            var data = archive.Open(entry);
            var existing = Fmg.Read(data.Span);
            var additions = new Dictionary<int, string>();
            var owners = new Dictionary<int, string>();
            foreach (var contribution in table)
            {
                var package = contribution.Package;
                foreach (var (id, texts) in ((FmgPatch)contribution.Patch).Texts)
                {
                    if (!Reservations.Holds(package.Manifest.Reserves.Texts, id))
                    {
                        problems.Add($"{package.Id} : le texte {id} n'est pas dans ses réservations « texts ».");
                    }
                    else if (existing.ContainsKey(id))
                    {
                        problems.Add($"{package.Id} : le texte {id} existe déjà dans le FMG {table.Key} ({gamePath}).");
                    }
                    else if (!owners.TryAdd(id, package.Id))
                    {
                        problems.Add($"{package.Id} et {owners[id]} : même texte {id} dans le FMG {table.Key}.");
                    }
                    else
                    {
                        additions[id] = texts.GetValueOrDefault(language) ?? texts[FmgPatch.FallbackLanguage];
                    }
                }
            }

            replacements[entry.Id] = Fmg.AddTexts(data.Span, additions);
        }

        return problems.Count == 0 ? Dcx.Compress(container.Header, archive.Rebuild(replacements)) : throw new BbmodException(problems);
    }
}
