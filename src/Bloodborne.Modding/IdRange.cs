using System.Globalization;

namespace Bloodborne.Modding;

/// <summary>An inclusive range of identifiers, written <c>9980</c> or <c>72100960-72100979</c>.</summary>
public readonly record struct IdRange(long First, long Last)
{
    public static IdRange Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var parts = text.Split('-', 2, StringSplitOptions.TrimEntries);
        if (!long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var first) ||
            (parts.Length == 2 && !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out _)))
        {
            throw new BbmodException($"« {text} » n'est ni un identifiant ni une plage a-b.");
        }

        var last = parts.Length == 2 ? long.Parse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture) : first;
        return last >= first ? new IdRange(first, last) : throw new BbmodException($"Plage à l'envers : « {text} ».");
    }

    public bool Contains(long id) => id >= First && id <= Last;

    public bool Overlaps(IdRange other) => First <= other.Last && other.First <= Last;

    public override string ToString() =>
        First == Last ? First.ToString(CultureInfo.InvariantCulture) : string.Create(CultureInfo.InvariantCulture, $"{First}-{Last}");
}

/// <summary>Identifiers a package owns (standard § 5): no two installed packages may overlap.</summary>
public sealed record Reservations(IReadOnlyList<IdRange> EventFlags, IReadOnlyList<IdRange> Events, IReadOnlyList<IdRange> Texts)
{
    public static Reservations None { get; } = new([], [], []);

    public IEnumerable<(string Kind, IdRange Range)> All() =>
        EventFlags.Select(r => ("eventFlags", r))
            .Concat(Events.Select(r => ("events", r)))
            .Concat(Texts.Select(r => ("texts", r)));

    public static bool Holds(IReadOnlyList<IdRange> ranges, long id) => ranges.Any(r => r.Contains(id));
}
