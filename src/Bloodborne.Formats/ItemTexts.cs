namespace Bloodborne.Formats;

/// <summary>Reads FMG tables of a language's <c>item.msgbnd.dcx</c>.</summary>
public static class ItemTexts
{
    /// <summary>The FMG <paramref name="fmgId"/> (see <see cref="ItemTextIds"/>) in <paramref name="language"/>.</summary>
    public static IReadOnlyDictionary<int, string> Load(GameInstall game, string language, int fmgId)
    {
        ArgumentNullException.ThrowIfNull(game);
        var archive = Bnd4Archive.Read(Dcx.Decompress(File.ReadAllBytes(game.Resolve(GamePaths.ItemTexts(language)))).Body);
        return Fmg.Read(archive.Open(archive.FindById(fmgId)).Span);
    }
}
