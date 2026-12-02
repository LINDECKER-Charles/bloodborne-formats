namespace Bloodborne.Formats;

/// <summary>Paths of game files under <c>dvdroot_ps4</c>, with forward slashes.</summary>
public static class GamePaths
{
    public const string DataFolder = "dvdroot_ps4";
    public const string GameParam = "param/gameparam/gameparam.parambnd.dcx";
    public const string ParamDefs = "paramdef/paramdef.paramdefbnd.dcx";

    /// <summary>The event script every map runs (<c>common.emevd</c>), beside each map's own.</summary>
    public const string CommonEvents = "event/common.emevd.dcx";

    /// <summary>Item texts of a language folder of <c>msg</c> (engus, frafr, ...).</summary>
    public static string ItemTexts(string language) => $"msg/{language}/item.msgbnd.dcx";

    /// <summary>Menu texts of a language folder of <c>msg</c> (engus, frafr, ...).</summary>
    public static string MenuTexts(string language) => $"msg/{language}/menu.msgbnd.dcx";

    /// <summary>The folder of the talk-script bundles, one per map.</summary>
    public const string TalkFolder = "script/talk";

    /// <summary>The talk scripts of a map (<c>m21_00_00_00</c>: Hunter's Dream).</summary>
    public static string TalkScripts(string map) => $"{TalkFolder}/{map}.talkesdbnd.dcx";
}

/// <summary>FMG IDs in <c>item.msgbnd.dcx</c>.</summary>
public static class ItemTextIds
{
    public const int GoodsNames = 10;
    public const int WeaponNames = 11;
    public const int ProtectorNames = 12;
    public const int AccessoryNames = 13;
    public const int GoodsInfo = 20;
    public const int GoodsCaptions = 24;
}

/// <summary>
/// A dumped game folder (the one holding <c>eboot.bin</c> and <c>dvdroot_ps4</c>), read the way shadPS4 mounts
/// <c>/app0</c>: a file of <c>&lt;game&gt;-UPDATE</c> (or else <c>&lt;game&gt;-patch</c>) wins over the base game.
/// <c>&lt;game&gt;-mods</c> is left out on purpose: it is where mods go, not where they are made from.
/// </summary>
public sealed class GameInstall
{
    private GameInstall(string root, string? updateRoot)
    {
        Root = root;
        UpdateRoot = updateRoot;
    }

    /// <summary>The game folder, parent of <c>dvdroot_ps4</c>.</summary>
    public string Root { get; }

    /// <summary>The update overlay folder, when there is one.</summary>
    public string? UpdateRoot { get; }

    /// <summary>shadPS4's mod overlay folder (bbport reads it too).</summary>
    public string ModsRoot => Root + "-mods";

    /// <param name="path">The game folder, or its <c>dvdroot_ps4</c>.</param>
    public static GameInstall Open(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (string.Equals(Path.GetFileName(root), GamePaths.DataFolder, StringComparison.OrdinalIgnoreCase))
        {
            root = Path.GetDirectoryName(root)!;
        }

        if (!Directory.Exists(Path.Combine(root, GamePaths.DataFolder)))
        {
            throw new DirectoryNotFoundException($"No {GamePaths.DataFolder} folder in {root}: expected a dumped Bloodborne game folder.");
        }

        var update = new[] { root + "-UPDATE", root + "-patch" }.FirstOrDefault(Directory.Exists);
        return new GameInstall(root, update);
    }

    /// <summary>The file the game loads for <paramref name="dataPath"/> (relative to <c>dvdroot_ps4</c>).</summary>
    public string Resolve(string dataPath)
    {
        var relative = Path.Combine(GamePaths.DataFolder, dataPath.Replace('/', Path.DirectorySeparatorChar));
        if (UpdateRoot is not null && File.Exists(Path.Combine(UpdateRoot, relative)))
        {
            return Path.Combine(UpdateRoot, relative);
        }

        var path = Path.Combine(Root, relative);
        return File.Exists(path) ? path : throw new FileNotFoundException($"Game file {dataPath} not found under {Root}.", path);
    }
}
