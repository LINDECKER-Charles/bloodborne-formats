namespace Bloodborne.Formats;

/// <summary>The game's PARAMDEFs (<c>paramdef/paramdef.paramdefbnd.dcx</c>) by param type, with their row layouts.</summary>
public sealed class ParamDefCatalog
{
    private readonly Dictionary<string, ParamDef> _defs;
    private readonly Dictionary<string, ParamLayout> _layouts = new(StringComparer.Ordinal);

    private ParamDefCatalog(Dictionary<string, ParamDef> defs) => _defs = defs;

    public IReadOnlyCollection<ParamDef> All => _defs.Values;

    public static ParamDefCatalog Read(ReadOnlySpan<byte> paramDefArchiveDcx)
    {
        var archive = Bnd4Archive.Read(Dcx.Decompress(paramDefArchiveDcx).Body);
        var defs = new Dictionary<string, ParamDef>(StringComparer.Ordinal);
        foreach (var entry in archive.Entries)
        {
            var def = ParamDef.Read(archive.Open(entry).Span);
            if (!defs.TryAdd(def.ParamType, def))
            {
                throw new GameFileFormatException($"Two PARAMDEFs for {def.ParamType}.");
            }
        }

        return new ParamDefCatalog(defs);
    }

    public static ParamDefCatalog Load(GameInstall game)
    {
        ArgumentNullException.ThrowIfNull(game);
        return Read(File.ReadAllBytes(game.Resolve(GamePaths.ParamDefs)));
    }

    public ParamDef Get(string paramType) =>
        _defs.TryGetValue(paramType, out var def)
            ? def
            : throw new GameFileFormatException($"No PARAMDEF for {paramType}.");

    public ParamLayout Layout(string paramType)
    {
        if (!_layouts.TryGetValue(paramType, out var layout))
        {
            layout = ParamLayout.Compute(Get(paramType));
            _layouts[paramType] = layout;
        }

        return layout;
    }
}
