using Bloodborne.Formats;

namespace Bloodborne.Modding.Merging;

/// <summary>Standard § 4.1: field operations of every package on <c>gameparam.parambnd</c>, in place.</summary>
internal static class ParamMerge
{
    public static byte[] Apply(byte[] baseData, IReadOnlyList<Contribution> contributions, ParamDefCatalog defs)
    {
        var archive = GameParamArchive.Read(baseData);
        var tables = new Dictionary<string, ParamTable>(StringComparer.Ordinal);
        var problems = new List<string>();
        var fields = contributions
            .SelectMany(c => ((ParamPatch)c.Patch).Changes.Select(change => (c.Package.Id, ((ParamPatch)c.Patch).Param, Change: change)))
            .GroupBy(x => (x.Param, x.Change.Row, x.Change.Field));
        foreach (var field in fields)
        {
            var (param, rowId, fieldName) = field.Key;
            var where = $"{param}[{rowId}].{fieldName}";
            var who = string.Join(", ", field.Select(x => $"{x.Id} ({x.Change.Operation.ToString().ToLowerInvariant()} {x.Change.Value})"));
            var operations = field.Select(x => x.Change.Operation).Distinct().ToList();
            if (operations.Count > 1)
            {
                problems.Add($"{where} : opérations incompatibles : {who}.");
                continue;
            }

            if (operations[0] == ParamOperation.Set && field.Select(x => x.Change.Value).Distinct().Count() > 1)
            {
                problems.Add($"{where} : valeurs « set » différentes : {who}.");
                continue;
            }

            try
            {
                if (!tables.TryGetValue(param, out var table))
                {
                    table = archive.Open(param + ".param", defs);
                    tables[param] = table;
                }

                var row = table.Find(rowId) ?? throw new BbmodException($"{where} : la ligne {rowId} n'existe pas ({who}).");
                var layout = table.Layout[fieldName];
                var current = row.GetInteger(layout);
                var values = field.Select(x => x.Change.Value).ToList();
                var target = operations[0] switch
                {
                    ParamOperation.Max => Math.Max(current, values.Max()),
                    ParamOperation.Min => Math.Min(current, values.Min()),
                    _ => values[0],
                };
                if (layout.IsBitField)
                {
                    row.SetBits(layout, target >= 0 ? (ulong)target : throw new BbmodException($"{where} : valeur négative pour un champ de bits."));
                }
                else
                {
                    row.SetInteger(layout, target);
                }
            }
            catch (Exception error) when (error is BbmodException or GameFileFormatException or KeyNotFoundException or
                                              ArgumentOutOfRangeException or InvalidOperationException)
            {
                problems.AddRange(error is BbmodException bbmod ? bbmod.Problems : [$"{where} : {error.Message} ({who})."]);
            }
        }

        return problems.Count == 0 ? archive.Write() : throw new BbmodException(problems);
    }
}
