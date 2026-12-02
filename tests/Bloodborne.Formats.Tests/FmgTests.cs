using Bloodborne.Tests;

namespace Bloodborne.Formats.Tests;

public class FmgTests
{
    /// <summary>Every text bundle of the dump: menu and item of 22 languages, and the region bundles.</summary>
    private static IEnumerable<(string Bundle, Bnd4Archive Archive)> Bundles(GameInstall game)
    {
        var msg = Path.Combine(game.Root, GamePaths.DataFolder, "msg");
        foreach (var file in Directory.EnumerateFiles(msg, "*.msgbnd.dcx", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            yield return (Path.GetRelativePath(msg, file), Bnd4Archive.Read(Dcx.Decompress(File.ReadAllBytes(file)).Body));
        }
    }

    [Fact]
    public void Adding_no_text_keeps_every_fmg_of_the_game_byte_for_byte()
    {
        var game = TestGame.Require();
        var different = new List<string>();
        var count = 0;
        foreach (var (bundle, archive) in Bundles(game))
        {
            foreach (var entry in archive.Entries)
            {
                var data = archive.Open(entry).ToArray();
                count++;
                if (!Fmg.AddTexts(data, new Dictionary<int, string>()).AsSpan().SequenceEqual(data))
                {
                    different.Add($"{bundle}/{entry.Name}");
                }
            }
        }

        Assert.True(count > 0);
        Assert.Empty(different);
    }

    [Fact]
    public void Added_texts_fill_empty_slots_and_new_groups_and_keep_the_others()
    {
        var game = TestGame.Require();
        var archive = Bnd4Archive.Read(Dcx.Decompress(File.ReadAllBytes(game.Resolve(GamePaths.MenuTexts("engus")))).Body);
        var data = archive.Open(archive.FindById(30)).ToArray();
        var texts = Fmg.Read(data);
        var emptySlot = EmptySlot(data);
        var additions = new Dictionary<int, string>
        {
            [10019800] = "Sold",
            [10019801] = "Sold again",
            [999_999_990] = "Last",
            [emptySlot] = "In a gap",
        };

        var reread = Fmg.Read(Fmg.AddTexts(data, additions));

        Assert.Equal(texts.Concat(additions).OrderBy(t => t.Key), reread.OrderBy(t => t.Key));
    }

    [Fact]
    public void Adding_a_text_that_exists_is_refused()
    {
        var game = TestGame.Require();
        var archive = Bnd4Archive.Read(Dcx.Decompress(File.ReadAllBytes(game.Resolve(GamePaths.MenuTexts("engus")))).Body);
        var data = archive.Open(archive.FindById(30)).ToArray();
        var taken = Fmg.Read(data).Keys.First();

        Assert.Throws<ArgumentException>(() => Fmg.AddTexts(data, new Dictionary<int, string> { [taken] = "x" }));
    }

    /// <summary>An ID inside a group of <paramref name="fmg"/> whose slot has no text.</summary>
    private static int EmptySlot(byte[] fmg)
    {
        var texts = Fmg.Read(fmg);
        var groups = BitConverter.ToInt32(fmg, 0x0C);
        for (var g = 0; g < groups; g++)
        {
            var first = BitConverter.ToInt32(fmg, 0x28 + (g * 16) + 4);
            var last = BitConverter.ToInt32(fmg, 0x28 + (g * 16) + 8);
            for (var id = first; id <= last; id++)
            {
                if (!texts.ContainsKey(id))
                {
                    return id;
                }
            }
        }

        throw new InvalidOperationException("No empty slot in this FMG.");
    }
}
