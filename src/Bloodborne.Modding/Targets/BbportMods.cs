using System.Text.Json;
using Bloodborne.Formats;

namespace Bloodborne.Modding.Targets;

/// <summary>
/// bbport's view of its mods folder (<c>scripts/mods.py</c>, bbport 1.9.8.6), read only: which folders are mods, where
/// their game files sit, and the load order <c>mods.json</c> gives them.
/// </summary>
public sealed class BbportMods
{
    /// <summary>Top-level folders of the game's dvdroot_ps4: a mod made of these is a dvdroot_ps4 itself.</summary>
    private static readonly HashSet<string> GameFolders = new(
        ["action", "chr", "event", "facegen", "font", "map", "menu", "movie", "msg", "mtd", "obj", "other", "param",
         "paramdef", "parts", "remo", "script", "sfx", "shader", "sound"],
        StringComparer.OrdinalIgnoreCase);

    /// <summary>Files beside a mod that are not part of it (notes, previews), which bbport looks through.</summary>
    private static readonly HashSet<string> ExtraSuffixes = new(
        ["", ".txt", ".md", ".ini", ".json", ".pdf", ".rtf", ".nfo", ".url", ".htm", ".html", ".jpg", ".jpeg", ".png", ".webp", ".gif", ".bmp"],
        StringComparer.OrdinalIgnoreCase);

    private static readonly string[] Wrappers =
        ["", "app0", "CUSA03173", "CUSA00900", "CUSA00207", "CUSA00208", "CUSA00299", "CUSA01363", "CUSA03179", "CUSA03014", "CUSA03023"];

    private readonly string _modsDir;

    private BbportMods(string modsDir, IReadOnlyList<string> selected, bool configured)
    {
        _modsDir = modsDir;
        Selected = selected;
        Configured = configured;
    }

    /// <summary>Enabled mods in load order (later wins), as bbport would select them now.</summary>
    public IReadOnlyList<string> Selected { get; }

    /// <summary>Whether <c>mods.json</c> exists (no file: every mod, alphabetically).</summary>
    public bool Configured { get; }

    /// <summary>
    /// Reads the folder and <paramref name="configPath"/>. <paramref name="alsoAvailable"/> counts as a mod even before
    /// it exists, so the merge folder gets the place bbport will give it once written.
    /// </summary>
    public static BbportMods Load(string modsDir, string configPath, string? alsoAvailable = null)
    {
        var available = Directory.Exists(modsDir)
            ? Directory.EnumerateDirectories(modsDir)
                .Select(Path.GetFileName)
                .OfType<string>()
                // Like bbport (mods.py, available): any folder with a content root, dot-named ones included.
                .Where(name => ContentRoot(Path.Combine(modsDir, name)) is not null)
                .ToList()
            : [];
        if (alsoAvailable is not null && !available.Contains(alsoAvailable, StringComparer.Ordinal))
        {
            available.Add(alsoAvailable);
        }

        // Python's (casefold, name) order: lower case, so '_' sorts before letters as it does for bbport.
#pragma warning disable CA1308
        available = [.. available.OrderBy(n => n.ToLowerInvariant(), StringComparer.Ordinal).ThenBy(n => n, StringComparer.Ordinal)];
#pragma warning restore CA1308
        if (!File.Exists(configPath))
        {
            return new BbportMods(modsDir, available, configured: false);
        }

        List<string> order;
        HashSet<string> disabled;
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllText(configPath));
            order = Names(json.RootElement, "order");
            disabled = [.. Names(json.RootElement, "disabled")];
        }
        catch (JsonException error)
        {
            throw new BbmodException($"{configPath} illisible : {error.Message}", error);
        }

        var selected = order.Concat(available)
            .Where(n => available.Contains(n, StringComparer.Ordinal) && !disabled.Contains(n))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        return new BbportMods(modsDir, selected, configured: true);
    }

    /// <summary>The file a mod folder supplies for <paramref name="gamePath"/>, or null.</summary>
    public string? FileOf(string modName, string gamePath)
    {
        var root = ContentRoot(Path.Combine(_modsDir, modName));
        if (root is null)
        {
            return null;
        }

        var relative = gamePath.Replace('/', Path.DirectorySeparatorChar);
        var path = root.Value.IsDvdroot
            ? Path.Combine(root.Value.Path, relative)
            : GameFolders.Contains(gamePath.Split('/')[0]) ? Path.Combine(root.Value.Path, relative) : null;
        return path is not null && File.Exists(path) ? path : null;
    }

    /// <summary>
    /// Where a mod's game files are: a <c>dvdroot_ps4</c> folder (directly, under <c>app0</c> or a serial), or a folder
    /// holding the game's own top-level folders; up to three wrapper folders deep.
    /// </summary>
    private static (string Path, bool IsDvdroot)? ContentRoot(string folder, int depth = 0)
    {
        if (!Directory.Exists(folder))
        {
            return null;
        }

        foreach (var wrapper in Wrappers)
        {
            var dvdroot = Path.Combine(folder, wrapper, GamePaths.DataFolder);
            if (Directory.Exists(dvdroot))
            {
                return (dvdroot, true);
            }
        }

        var entries = new DirectoryInfo(folder).EnumerateFileSystemInfos().Where(e => !e.Name.StartsWith('.')).ToList();
        var folders = entries.OfType<DirectoryInfo>().ToList();
        if (folders.Any(f => GameFolders.Contains(f.Name)))
        {
            return (folder, false);
        }

        return depth < 3 && folders.Count == 1 && entries.OfType<FileInfo>().All(f => ExtraSuffixes.Contains(f.Extension))
            ? ContentRoot(folders[0].FullName, depth + 1)
            : null;
    }

    private static List<string> Names(JsonElement root, string property) =>
        root.TryGetProperty(property, out var list) && list.ValueKind == JsonValueKind.Array
            ? [.. list.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()!)]
            : [];
}
