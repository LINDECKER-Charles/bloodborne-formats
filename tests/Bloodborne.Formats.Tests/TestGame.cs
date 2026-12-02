using System.Text.Json;
using Bloodborne.Formats;

namespace Bloodborne.Tests;

/// <summary>
/// The user's dumped game, for tests that need real files: <c>BB_GAME_DIR</c>, else <c>gameDir</c> of the repository's
/// <c>local.settings.json</c>. Tests skip when neither points to a game: game files are never part of the repository.
/// </summary>
internal static class TestGame
{
    private static readonly Lazy<GameInstall?> Game = new(Locate);

    public static GameInstall Require()
    {
        var game = Game.Value;
        Assert.SkipWhen(game is null, "No dumped game: set BB_GAME_DIR or gameDir in local.settings.json.");
        return game!;
    }

    private static GameInstall? Locate()
    {
        var path = Environment.GetEnvironmentVariable("BB_GAME_DIR") ?? FromLocalSettings();
        return path is not null && Directory.Exists(Path.Combine(path, GamePaths.DataFolder)) ? GameInstall.Open(path) : null;
    }

    private static string? FromLocalSettings()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var settings = Path.Combine(dir.FullName, "local.settings.json");
            if (File.Exists(settings))
            {
                using var json = JsonDocument.Parse(File.ReadAllText(settings), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
                return json.RootElement.TryGetProperty("gameDir", out var value) ? value.GetString() : null;
            }
        }

        return null;
    }
}
