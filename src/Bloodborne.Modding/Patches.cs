namespace Bloodborne.Modding;

/// <summary>One modification a package declares (standard § 4).</summary>
public abstract record Patch
{
    /// <summary>Files of the package this patch reads, relative to the package folder.</summary>
    public virtual IEnumerable<string> PackageFiles => [];
}

public enum ParamOperation
{
    /// <summary>The field takes the value; every package setting it must agree.</summary>
    Set,

    /// <summary>The field is at least the value: the highest wins, the base included (never lowered).</summary>
    Max,

    /// <summary>The field is at most the value: the lowest wins, the base included (never raised).</summary>
    Min,
}

public sealed record ParamFieldChange(int Row, string Field, ParamOperation Operation, long Value);

/// <summary>§ 4.1: integer fields of existing rows of one table of <c>gameparam.parambnd</c>.</summary>
/// <param name="Param">The table's file name without <c>.param</c> (<c>EquipParamGoods</c>).</param>
public sealed record ParamPatch(string Param, IReadOnlyList<ParamFieldChange> Changes) : Patch;

/// <summary>§ 4.2: events appended to an EMEVD file; the fragment's event 0 is appended to the file's event 0.</summary>
public sealed record EmevdPatch(string GamePath, string Fragment) : Patch
{
    public override IEnumerable<string> PackageFiles => [Fragment];
}

/// <summary>§ 4.3: a graft (one-machine ESD fragment) hooked into every script of the named carriers.</summary>
public sealed record EsdPatch(IReadOnlyList<string> Carriers, string Fragment) : Patch
{
    public override IEnumerable<string> PackageFiles => [Fragment];
}

public enum TextBundle
{
    Menu,
    Item,
}

/// <summary>§ 4.4: new texts of one FMG of <c>msg/&lt;language&gt;/&lt;bundle&gt;.msgbnd</c>, by id then language.</summary>
public sealed record FmgPatch(TextBundle Bundle, int Fmg, IReadOnlyDictionary<int, IReadOnlyDictionary<string, string>> Texts) : Patch
{
    public const string FallbackLanguage = "engus";
}

/// <summary>§ 4.5: a whole file, exclusive to its package.</summary>
public sealed record FilePatch(string GamePath, string Source) : Patch
{
    public override IEnumerable<string> PackageFiles => [Source];
}
