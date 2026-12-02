using Bloodborne.Tests;

namespace Bloodborne.Formats.Tests;

/// <summary>Writing FMG text tables, byte for byte (skipped without a dump, see <see cref="TestGame"/>).</summary>
public class FmgWriteTests
{
    [Fact]
    public void Writing_every_fmg_back_from_its_own_texts_gives_the_original()
    {
        var game = TestGame.Require();
        var count = 0;
        foreach (var archive in TextArchives(game))
        {
            foreach (var entry in archive.Entries)
            {
                var original = archive.Open(entry).ToArray();

                Assert.True(original.AsSpan().SequenceEqual(Fmg.Write(original, Fmg.Read(original))), entry.Path);
                count++;
            }
        }

        Assert.True(count >= 41);
    }

    [Fact]
    public void Added_fmg_texts_read_back()
    {
        var game = TestGame.Require();
        foreach (var archive in TextArchives(game))
        {
            foreach (var entry in archive.Entries)
            {
                var original = archive.Open(entry).ToArray();
                var texts = Fmg.Read(original);
                var ids = texts.Keys.Order().ToList();
                if (ids.Count == 0)
                {
                    continue;
                }

                var wide = Enumerable.Range(1, ids.Count - 1).FirstOrDefault(i => ids[i] - ids[i - 1] > 1000);
                var additions = new List<int> { ids[^1] + 100, ids[^1] + 1, ids[0] - 5 };
                if (wide > 0)
                {
                    additions.Add(ids[wide - 1] + 500);
                }

                foreach (var id in additions)
                {
                    var expected = texts.ToDictionary(t => t.Key, t => t.Value);
                    expected[id] = "Ajout " + id;

                    var written = Fmg.Write(original, expected);

                    Assert.Equal(expected.OrderBy(t => t.Key), Fmg.Read(written).OrderBy(t => t.Key));
                    Assert.Equal(expected.Keys.Order(), Fmg.Read(Fmg.Write(written, expected)).Keys.Order());
                }
            }
        }
    }

    private static IEnumerable<Bnd4Archive> TextArchives(GameInstall game)
    {
        var msg = Path.Combine(game.Root, GamePaths.DataFolder, "msg");
        var languages = Directory.EnumerateDirectories(msg)
            .Select(Path.GetFileName)
            .Where(language => File.Exists(Path.Combine(msg, language!, "item.msgbnd.dcx")));
        foreach (var language in languages)
        {
            foreach (var name in new[] { "item", "menu" })
            {
                yield return Bnd4Archive.Read(Dcx.Decompress(File.ReadAllBytes(game.Resolve($"msg/{language}/{name}.msgbnd.dcx"))).Body);
            }
        }
    }
}
