namespace Bloodborne.Formats;

/// <summary>
/// <c>gameparam.parambnd.dcx</c> opened for in-place edits: tables are views on the decompressed archive,
/// so field changes that keep every size end up in <see cref="Write"/> without re-laying the archive out.
/// </summary>
public sealed class GameParamArchive
{
    private readonly DcxFile _container;

    private GameParamArchive(DcxFile container, Bnd4Archive archive)
    {
        _container = container;
        Archive = archive;
    }

    public Bnd4Archive Archive { get; }

    public static GameParamArchive Read(ReadOnlySpan<byte> dcxFile)
    {
        var container = Dcx.Decompress(dcxFile);
        return new GameParamArchive(container, Bnd4Archive.Read(container.Body));
    }

    /// <summary>The table stored as <paramref name="fileName"/> (<c>EquipParamGoods.param</c>), typed by its own header.</summary>
    public ParamTable Open(string fileName, ParamDefCatalog defs)
    {
        ArgumentNullException.ThrowIfNull(defs);
        var data = Archive.Open(Archive.Find(fileName));
        return ParamTable.Read(data, defs.Layout(ParamTable.ReadParamType(data.Span)));
    }

    /// <summary>The archive, edits included, as a DCX file under the original header.</summary>
    public byte[] Write() => Dcx.Compress(_container.Header, Archive.Data);

    /// <summary>
    /// The archive as a DCX file under the original header, with some tables replaced by new bytes of any size
    /// (keyed by file name, as for <see cref="Open"/>) and the archive laid out again by <see cref="Bnd4Archive.Rebuild"/>.
    /// </summary>
    public byte[] Write(IReadOnlyDictionary<string, byte[]> replacedTables)
    {
        ArgumentNullException.ThrowIfNull(replacedTables);
        var byId = replacedTables.ToDictionary(t => Archive.Find(t.Key).Id, t => t.Value);
        return Dcx.Compress(_container.Header, Archive.Rebuild(byId));
    }
}
