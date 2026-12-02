using Bloodborne.Formats;

namespace Bloodborne.Modding;

public static class CarrierGroups
{
    public const string LampMain = "lamp-main";
    public const string LampChalice = "lamp-chalice";
    public const string Doll = "doll";

    /// <summary>Both lamp groups.</summary>
    public const string Lamp = "lamp";
}

/// <summary>
/// A character whose talk script runs continuously and accepts grafts (standard § 4.3.1): its script, its root machine,
/// and the entity that carries it (for events that act on the carrier, such as 2004:50 talk distance).
/// </summary>
public sealed record Carrier(string Group, string Map, string Script, long Machine, int Entity)
{
    /// <summary>The root-machine state grafts hook into: the one that calls the carrier's own menus.</summary>
    public const long HookState = 1;

    public string Bundle => $"script/talk/{Map}.talkesdbnd.dcx";

    /// <summary>Conditions the hook state has in the game (the Doll checks <c>IsClientPlayer() == 1</c>; lamps have none).</summary>
    public int GameHookConditions => Group == CarrierGroups.Doll ? 1 : 0;

    public override string ToString() => $"{Map}/{Script}";
}

/// <summary>
/// The carriers of standard version 1, surveyed offline on the 1.09 dump and bbport's rebirth layer: every lamp's
/// invisible c9010 character (one per lamp, <c>t&lt;map&gt;00n</c>) and the Doll's three scripts.
/// </summary>
public static class CarrierCatalog
{
    public static IReadOnlyList<Carrier> All { get; } =
    [
        new(CarrierGroups.Doll, "m21_00_00_00", "t210304.esd", 1, 2100700),
        new(CarrierGroups.Doll, "m21_00_00_00", "t210305.esd", 1, 2100600),
        new(CarrierGroups.Doll, "m21_00_00_00", "t210306.esd", 1, 2100800),
        new(CarrierGroups.LampChalice, "m29_00_00_00", "t290110.esd", 1, 2900950),
        new(CarrierGroups.LampChalice, "m29_00_00_00", "t290111.esd", 1, 2900951),
        new(CarrierGroups.LampChalice, "m29_00_00_00", "t290112.esd", 1, 2900952),
        new(CarrierGroups.LampChalice, "m29_00_00_00", "t290113.esd", 1, 2900953),
        new(CarrierGroups.LampChalice, "m29_00_00_00", "t290114.esd", 1, 2900954),
        new(CarrierGroups.LampChalice, "m29_00_00_00", "t290115.esd", 1, 2900955),
        new(CarrierGroups.LampChalice, "m29_00_00_00", "t290116.esd", 1, 2900956),
        new(CarrierGroups.LampChalice, "m29_00_00_00", "t290117.esd", 1, 2900957),
        new(CarrierGroups.LampChalice, "m29_00_00_00", "t290118.esd", 1, 2900958),
        new(CarrierGroups.LampMain, "m21_01_00_00", "t211000.esd", 0, 2110950),
        new(CarrierGroups.LampMain, "m22_00_00_00", "t220000.esd", 0, 2200950),
        new(CarrierGroups.LampMain, "m22_00_00_00", "t220001.esd", 0, 2200951),
        new(CarrierGroups.LampMain, "m23_00_00_00", "t230000.esd", 0, 2300950),
        new(CarrierGroups.LampMain, "m23_00_00_00", "t230001.esd", 0, 2300951),
        new(CarrierGroups.LampMain, "m23_00_00_00", "t230002.esd", 0, 2300952),
        new(CarrierGroups.LampMain, "m24_00_00_00", "t240000.esd", 0, 2400950),
        new(CarrierGroups.LampMain, "m24_00_00_00", "t240001.esd", 0, 2400951),
        new(CarrierGroups.LampMain, "m24_01_00_00", "t241000.esd", 0, 2410950),
        new(CarrierGroups.LampMain, "m24_01_00_00", "t241001.esd", 0, 2410951),
        new(CarrierGroups.LampMain, "m24_01_00_00", "t241002.esd", 0, 2410952),
        new(CarrierGroups.LampMain, "m24_01_00_00", "t241003.esd", 0, 2410953),
        new(CarrierGroups.LampMain, "m24_02_00_00", "t242000.esd", 0, 2420950),
        new(CarrierGroups.LampMain, "m24_02_00_00", "t242001.esd", 0, 2420951),
        new(CarrierGroups.LampMain, "m24_02_00_00", "t242002.esd", 0, 2420952),
        new(CarrierGroups.LampMain, "m25_00_00_00", "t250000.esd", 0, 2500950),
        new(CarrierGroups.LampMain, "m25_00_00_00", "t250001.esd", 0, 2500951),
        new(CarrierGroups.LampMain, "m25_00_00_00", "t250002.esd", 0, 2500952),
        new(CarrierGroups.LampMain, "m26_00_00_00", "t260000.esd", 0, 2600950),
        new(CarrierGroups.LampMain, "m26_00_00_00", "t260001.esd", 0, 2600951),
        new(CarrierGroups.LampMain, "m26_00_00_00", "t260002.esd", 0, 2600952),
        new(CarrierGroups.LampMain, "m26_00_00_00", "t260003.esd", 0, 2600953),
        new(CarrierGroups.LampMain, "m27_00_00_00", "t270000.esd", 0, 2700950),
        new(CarrierGroups.LampMain, "m27_00_00_00", "t270001.esd", 0, 2700951),
        new(CarrierGroups.LampMain, "m28_00_00_00", "t280000.esd", 0, 2800950),
        new(CarrierGroups.LampMain, "m28_00_00_00", "t280001.esd", 0, 2800951),
        new(CarrierGroups.LampMain, "m28_00_00_00", "t280002.esd", 0, 2800952),
        new(CarrierGroups.LampMain, "m28_00_00_00", "t280003.esd", 0, 2800953),
        new(CarrierGroups.LampMain, "m32_00_00_00", "t320000.esd", 0, 3200950),
        new(CarrierGroups.LampMain, "m32_00_00_00", "t320001.esd", 0, 3200951),
        new(CarrierGroups.LampMain, "m32_00_00_00", "t320002.esd", 0, 3200952),
        new(CarrierGroups.LampMain, "m32_00_00_00", "t320003.esd", 0, 3200953),
        new(CarrierGroups.LampMain, "m33_00_00_00", "t330000.esd", 0, 3300950),
        new(CarrierGroups.LampMain, "m33_00_00_00", "t330001.esd", 0, 3300951),
        new(CarrierGroups.LampMain, "m34_00_00_00", "t340000.esd", 0, 3400950),
        new(CarrierGroups.LampMain, "m34_00_00_00", "t340001.esd", 0, 3400951),
        new(CarrierGroups.LampMain, "m34_00_00_00", "t340002.esd", 0, 3400952),
        new(CarrierGroups.LampMain, "m34_00_00_00", "t340003.esd", 0, 3400953),
        new(CarrierGroups.LampMain, "m35_00_00_00", "t350000.esd", 0, 3500950),
        new(CarrierGroups.LampMain, "m35_00_00_00", "t350001.esd", 0, 3500951),
        new(CarrierGroups.LampMain, "m35_00_00_00", "t350002.esd", 0, 3500952),
        new(CarrierGroups.LampMain, "m36_00_00_00", "t360000.esd", 0, 3600950),
        new(CarrierGroups.LampMain, "m36_00_00_00", "t360001.esd", 0, 3600951),
        new(CarrierGroups.LampMain, "m36_00_00_00", "t360002.esd", 0, 3600952),
    ];

    /// <summary>The carriers a graft names: groups (<c>lamp</c>, <c>lamp-main</c>, <c>lamp-chalice</c>, <c>doll</c>) or one script (<c>m24_01_00_00/t241000.esd</c>).</summary>
    public static IReadOnlyList<Carrier> Resolve(IEnumerable<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        var carriers = new List<Carrier>();
        foreach (var name in names)
        {
            var matches = name == CarrierGroups.Lamp
                ? All.Where(c => c.Group is CarrierGroups.LampMain or CarrierGroups.LampChalice).ToList()
                : All.Where(c => c.Group == name || c.ToString() == name).ToList();
            carriers.AddRange(matches.Count > 0
                ? matches
                : throw new BbmodException($"Porteur inconnu : « {name} » (lamp, lamp-main, lamp-chalice, doll, ou <carte>/<script>.esd)."));
        }

        return [.. carriers.Distinct()];
    }

    /// <summary>
    /// Why <paramref name="script"/> is not the carrier this catalogue describes, or null. Checked on the base before
    /// grafting: state 0 goes to state 1 unconditionally, state 1 calls one machine and has the game's conditions only.
    /// Any other shape means another mod (or a bbport update) changed the root, and a graft could land in the wrong place.
    /// </summary>
    public static string? CheckShape(EsdScript script, Carrier carrier)
    {
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(carrier);
        var machine = script.FindMachine(carrier.Machine);
        var start = machine?.FindState(0);
        var hook = machine?.FindState(Carrier.HookState);
        if (machine is null || start is null || hook is null)
        {
            return $"{carrier} : machine {carrier.Machine} ou ses états 0 et 1 introuvables.";
        }

        var startsAtHook = start.Conditions is [var only] && only.Target == hook && only.Evaluator.Span.SequenceEqual(EsdBytecode.True.Span) &&
                           start.EntryCommands.Count == 0;
        var callsMenus = hook.EntryCommands is [var call] && call.Bank == 6;
        return startsAtHook && callsMenus && hook.Conditions.Count == carrier.GameHookConditions
            ? null
            : $"{carrier} : la racine n'a plus la forme du jeu (état 1 : {hook.EntryCommands.Count} commande(s) d'entrée, " +
              $"{hook.Conditions.Count} condition(s), {carrier.GameHookConditions} attendue(s)). Un mod hors standard ou une mise " +
              "à jour de bbport l'a modifiée : convertissez ce mod au standard ou retirez-le.";
    }
}
