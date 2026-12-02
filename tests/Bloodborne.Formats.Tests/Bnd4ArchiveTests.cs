using Bloodborne.Tests;

namespace Bloodborne.Formats.Tests;

public class Bnd4ArchiveTests
{
    private static readonly string[] TextBundles = ["menu.msgbnd.dcx", "item.msgbnd.dcx"];

    [Fact]
    public void Rebuilding_without_replacements_reproduces_every_covered_archive()
    {
        var game = TestGame.Require();
        var archives = 0;
        foreach (var path in CoveredArchives(game))
        {
            var body = Dcx.Decompress(File.ReadAllBytes(path)).Body;
            Assert.True(Bnd4Archive.Read(body).Rebuild(new Dictionary<int, byte[]>()).AsSpan().SequenceEqual(body), path);
            archives++;
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"{archives} BND4 archives rebuilt identically.");
    }

    [Fact]
    public void A_resized_file_moves_the_following_ones_to_16_byte_boundaries()
    {
        var game = TestGame.Require();
        var archive = Bnd4Archive.Read(Dcx.Decompress(File.ReadAllBytes(game.Resolve(GamePaths.MenuTexts("engus")))).Body);
        var target = archive.Entries[0];
        var replacement = new byte[] { 1, 2, 3 };

        var rebuilt = Bnd4Archive.Read(archive.Rebuild(new Dictionary<int, byte[]> { [target.Id] = replacement }));

        Assert.Equal(replacement, rebuilt.Open(rebuilt.FindById(target.Id)).ToArray());
        Assert.Equal(archive.Entries.Select(e => (e.Id, e.Path)), rebuilt.Entries.Select(e => (e.Id, e.Path)));
        Assert.All(rebuilt.Entries, e => Assert.Equal(0, e.Offset % 16));
        Assert.Equal(rebuilt.Entries[^1].Offset + rebuilt.Entries[^1].Size, rebuilt.Data.Length);
        foreach (var entry in archive.Entries.Skip(1))
        {
            Assert.True(archive.Open(entry).Span.SequenceEqual(rebuilt.Open(rebuilt.FindById(entry.Id)).Span), entry.Name);
        }
    }

    [Fact]
    public void An_unknown_file_id_is_refused()
    {
        var game = TestGame.Require();
        var archive = Bnd4Archive.Read(Dcx.Decompress(File.ReadAllBytes(game.Resolve(GamePaths.MenuTexts("engus")))).Body);

        Assert.Throws<ArgumentException>(() => archive.Rebuild(new Dictionary<int, byte[]> { [int.MinValue] = [] }));
    }

    /// <summary>Talk bundles, menu and item texts of every language, and the gameparam bundle.</summary>
    private static string[] CoveredArchives(GameInstall game)
    {
        var data = Path.Combine(game.Root, GamePaths.DataFolder);
        var talk = Directory.GetFiles(Path.Combine(data, GamePaths.TalkFolder), "*.talkesdbnd.dcx");
        var texts = Directory.GetDirectories(Path.Combine(data, "msg"))
            .SelectMany(language => TextBundles.Select(file => Path.Combine(language, file)))
            .Where(File.Exists);
        string[] all = [.. talk, .. texts, game.Resolve(GamePaths.GameParam)];
        Assert.NotEmpty(talk);
        Assert.NotEmpty(texts);
        return all;
    }
}
