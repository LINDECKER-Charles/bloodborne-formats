namespace Bloodborne.Modding.Merging;

/// <summary>The copy of a game file the game loads without the merge (standard § 6, step 2).</summary>
/// <param name="GamePath">Path under <c>dvdroot_ps4</c>, forward slashes.</param>
/// <param name="Provider">Who supplies it: <c>jeu</c>, a bbport layer, <c>&lt;jeu&gt;-mods</c>, or an ordinary mod's folder name.</param>
/// <param name="Location">The file on disk.</param>
public sealed record BaseFile(string GamePath, string Provider, string Location)
{
    public byte[] Read() => File.ReadAllBytes(Location);
}

/// <summary>Resolves bases for one target (bbport, shadPS4, or a test fixture).</summary>
public interface IBaseFiles
{
    /// <summary>The base of <paramref name="gamePath"/>, or null when neither the game nor any layer has the file.</summary>
    BaseFile? Find(string gamePath);
}

/// <summary>Game paths compare like bbport and Windows do: case-insensitively, with forward slashes.</summary>
public static class GamePathComparer
{
    public static StringComparer Instance => StringComparer.OrdinalIgnoreCase;

    public static string Normalize(string gamePath)
    {
        ArgumentNullException.ThrowIfNull(gamePath);
        return gamePath.Replace('\\', '/').TrimStart('/');
    }
}
