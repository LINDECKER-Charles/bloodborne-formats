using Bloodborne.Formats;

namespace Bloodborne.Modding.Merging;

/// <summary>Standard § 4.2: events appended to an EMEVD file, and lines appended to its event 0.</summary>
internal static class EmevdMerge
{
    /// <summary>Instructions that end an event (EMEDF banks 1000, 1003, 1005): lines appended after one may never run.</summary>
    private static readonly HashSet<(int Bank, int Id)> Ends =
    [
        (1000, 2), (1000, 4), (1000, 6), (1000, 8),
        (1003, 2), (1003, 4), (1003, 6), (1003, 8), (1003, 10), (1003, 13), (1003, 16),
        (1005, 2),
    ];

    public static byte[] Apply(string gamePath, byte[] baseData, IReadOnlyList<Contribution> contributions)
    {
        var container = Dcx.Decompress(baseData);
        var events = Emevd.Read(container.Body);
        // Event 0 is only needed by fragments that add lines to it (area files such as m21.emevd have none).
        var constructor = events.Find(0);
        var ends = constructor?.Instructions.Where(i => Ends.Contains((i.Bank, i.Id))).ToList() ?? [];
        var problems = new List<string>();

        var taken = events.Events.Select(e => e.Id).ToHashSet();
        foreach (var contribution in contributions)
        {
            var package = contribution.Package;
            var patch = (EmevdPatch)contribution.Patch;
            Emevd fragment;
            try
            {
                fragment = Emevd.Read(Unwrap(package.ReadFile(patch.Fragment)));
            }
            catch (GameFileFormatException error)
            {
                problems.Add($"{package.Id} : fragment {patch.Fragment} illisible : {error.Message}");
                continue;
            }

            // Only the fragment's events count: its linked files and strings are the template's, and the base keeps its own.
            foreach (var added in fragment.Events)
            {
                if (added.Id == 0)
                {
                    if (added.Parameters.Count > 0)
                    {
                        problems.Add($"{package.Id} : l'événement 0 du fragment {patch.Fragment} a des paramètres.");
                    }

                    if (constructor is null)
                    {
                        problems.Add($"{package.Id} : {gamePath} n'a pas d'événement 0 auquel ajouter des lignes.");
                    }
                    else if (ends.Count > 0)
                    {
                        problems.Add($"{package.Id} : l'événement 0 de {gamePath} peut finir avant les lignes ajoutées ({string.Join(", ", ends)}).");
                    }
                    else
                    {
                        constructor.Instructions.AddRange(added.Instructions);
                    }

                    continue;
                }

                if (!Reservations.Holds(package.Manifest.Reserves.Events, added.Id))
                {
                    problems.Add($"{package.Id} : l'événement {added.Id} n'est pas dans ses réservations « events ».");
                }
                else if (!taken.Add(added.Id))
                {
                    problems.Add($"{package.Id} : l'événement {added.Id} existe déjà dans {gamePath}.");
                }
                else
                {
                    events.Events.Add(new EmevdEvent(added.Id, added.RestBehavior, added.Instructions, added.Parameters));
                }
            }
        }

        return problems.Count == 0 ? Dcx.Compress(container.Header, events.Write()) : throw new BbmodException(problems);
    }

    /// <summary>Fragments are stored decompressed; a DCX one is accepted too.</summary>
    internal static byte[] Unwrap(byte[] data) => data.AsSpan().StartsWith("DCX\0"u8) ? Dcx.Decompress(data).Body : data;
}
