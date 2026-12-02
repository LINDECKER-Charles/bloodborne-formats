namespace Bloodborne.Formats.Tests;

public sealed class GameInstallTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("bb-game-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void An_update_file_wins_over_the_base_game_like_shadps4_mounts_it()
    {
        var game = Path.Combine(_root, "CUSA03173");
        Write(game, GamePaths.GameParam, "base");
        Write(game, GamePaths.ParamDefs, "base");
        Write(game + "-UPDATE", GamePaths.GameParam, "update");
        Write(game + "-patch", GamePaths.GameParam, "patch");

        var install = GameInstall.Open(Path.Combine(game, GamePaths.DataFolder));

        Assert.Equal(game, install.Root);
        Assert.Equal("update", File.ReadAllText(install.Resolve(GamePaths.GameParam)));
        Assert.Equal("base", File.ReadAllText(install.Resolve(GamePaths.ParamDefs)));
        Assert.Equal(game + "-mods", install.ModsRoot);
    }

    [Fact]
    public void The_patch_folder_is_used_when_there_is_no_update_folder()
    {
        var game = Path.Combine(_root, "CUSA00900");
        Write(game, GamePaths.GameParam, "base");
        Write(game + "-patch", GamePaths.GameParam, "patch");

        Assert.Equal("patch", File.ReadAllText(GameInstall.Open(game).Resolve(GamePaths.GameParam)));
    }

    [Fact]
    public void A_folder_without_dvdroot_ps4_is_not_a_game()
    {
        Assert.Throws<DirectoryNotFoundException>(() => GameInstall.Open(_root));
    }

    private static void Write(string gameRoot, string dataPath, string content)
    {
        var path = Path.Combine([gameRoot, GamePaths.DataFolder, .. dataPath.Split('/')]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }
}
