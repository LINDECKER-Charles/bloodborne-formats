using Bloodborne.Formats;
using Bloodborne.Modding;
using Bloodborne.Modding.Merging;
using Bloodborne.Tests;

namespace Bloodborne.Modding.Tests;

/// <summary>A temporary folder, deleted with the test.</summary>
internal sealed class TempFolder : IDisposable
{
    public TempFolder() => Directory.CreateDirectory(Path);

    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "bbmod-tests", Guid.NewGuid().ToString("N"));

    public string this[string relative] => System.IO.Path.Combine(Path, relative);

    public void Dispose()
    {
        if (Directory.Exists(Path))
        {
            Directory.Delete(Path, recursive: true);
        }
    }
}

/// <summary>Writes a package folder: manifest from its parts, plus any files.</summary>
internal static class Packages
{
    public static ModPackage Write(
        string folder,
        string id,
        IReadOnlyList<Patch> patches,
        Reservations? reserves = null,
        int order = 0,
        IReadOnlyDictionary<string, byte[]>? files = null)
    {
        Directory.CreateDirectory(folder);
        var manifest = new ModManifest(BbmodStandard.Version, id, id, "1.0.0", order, reserves ?? Reservations.None, patches);
        File.WriteAllText(Path.Combine(folder, BbmodStandard.ManifestFileName), manifest.ToJson());
        foreach (var (relative, data) in files ?? new Dictionary<string, byte[]>())
        {
            var path = Path.Combine(folder, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, data);
        }

        return ModPackage.Load(folder);
    }

    public static Reservations Events(long first, long last) => new([], [new IdRange(first, last)], []);
}

/// <summary>Bases straight from the dumped game, with optional overrides (a path to another file).</summary>
internal sealed class GameBases(GameInstall game, IReadOnlyDictionary<string, string>? overrides = null) : IBaseFiles
{
    public static GameBases Require() => new(TestGame.Require());

    public BaseFile? Find(string gamePath)
    {
        if (overrides is not null && overrides.TryGetValue(gamePath, out var file))
        {
            return new BaseFile(gamePath, "test", file);
        }

        try
        {
            return new BaseFile(gamePath, "jeu", game.Resolve(gamePath));
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }
}

internal static class Params
{
    public static long Read(byte[] gameParam, string param, int row, string field)
    {
        var game = TestGame.Require();
        var archive = GameParamArchive.Read(gameParam);
        var table = archive.Open(param + ".param", ParamDefCatalog.Load(game));
        return table.Find(row)!.GetInteger(field);
    }
}
