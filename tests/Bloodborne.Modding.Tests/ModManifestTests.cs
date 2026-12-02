using Bloodborne.Modding;

namespace Bloodborne.Modding.Tests;

public sealed class ModManifestTests
{
    private const string Valid = """
        {
          // comments and trailing commas are allowed
          "standard": 1,
          "id": "storage-overflow",
          "name": "Storage overflow",
          "version": "1.2.0",
          "order": 5,
          "reserves": { "eventFlags": ["72100960-72100979"], "events": [9980], "texts": [] },
          "patches": [
            { "kind": "param", "param": "EquipParamGoods", "rows": { "1230": { "maxRepositoryNum": { "max": 198 } } } },
            { "kind": "emevd", "file": "event/common.emevd.dcx", "fragment": "events/common.emevd" },
            { "kind": "esd", "carriers": ["lamp", "doll"], "fragment": "talk/seller.esd" },
            { "kind": "fmg", "bundle": "menu", "fmg": 30, "texts": { "10019800": { "engus": "Sold", "frafr": "Vendu" } } },
            { "kind": "file", "path": "chr/c9999.chrbnd.dcx", "source": "files/c9999.chrbnd.dcx" },
          ],
        }
        """;

    [Fact]
    public void A_valid_manifest_reads_every_patch_kind()
    {
        var manifest = ModManifest.Parse(Valid);

        Assert.Equal("storage-overflow", manifest.Id);
        Assert.Equal(5, manifest.Order);
        Assert.Equal([new IdRange(72100960, 72100979)], manifest.Reserves.EventFlags);
        Assert.Equal([new IdRange(9980, 9980)], manifest.Reserves.Events);
        Assert.Collection(
            manifest.Patches,
            p => Assert.Equal(new ParamFieldChange(1230, "maxRepositoryNum", ParamOperation.Max, 198), Assert.IsType<ParamPatch>(p).Changes.Single()),
            p => Assert.Equal("event/common.emevd.dcx", Assert.IsType<EmevdPatch>(p).GamePath),
            p => Assert.Equal(["lamp", "doll"], Assert.IsType<EsdPatch>(p).Carriers),
            p => Assert.Equal("Vendu", Assert.IsType<FmgPatch>(p).Texts[10019800]["frafr"]),
            p => Assert.Equal("files/c9999.chrbnd.dcx", Assert.IsType<FilePatch>(p).Source));
    }

    [Fact]
    public void Writing_then_reading_keeps_the_manifest()
    {
        var manifest = ModManifest.Parse(Valid);

        var again = ModManifest.Parse(manifest.ToJson());

        Assert.Equal(manifest.ToJson(), again.ToJson());
    }

    [Fact]
    public void Every_problem_is_reported_at_once()
    {
        const string json = """
            {
              "standard": 2,
              "id": "Bad Id",
              "name": "x",
              "version": "1",
              "reserves": { "flags": ["1"] },
              "patches": [
                { "kind": "emevd", "file": "dvdroot_ps4/event/common.emevd.dcx", "fragment": "../outside.emevd" },
                { "kind": "teleport" },
                { "kind": "param", "param": "EquipParamGoods", "rows": { "1230": { "maxNum": { "add": 1 } } } }
              ]
            }
            """;

        var error = Assert.Throws<BbmodException>(() => ModManifest.Parse(json));

        Assert.Contains(error.Problems, p => p.Contains("version 2 du standard", StringComparison.Ordinal));
        Assert.Contains(error.Problems, p => p.Contains("« id » invalide", StringComparison.Ordinal));
        Assert.Contains(error.Problems, p => p.Contains("reserves.flags", StringComparison.Ordinal));
        Assert.Contains(error.Problems, p => p.Contains("sans ce préfixe", StringComparison.Ordinal));
        Assert.Contains(error.Problems, p => p.Contains("sans « .. »", StringComparison.Ordinal));
        Assert.Contains(error.Problems, p => p.Contains("« teleport »", StringComparison.Ordinal));
        Assert.Contains(error.Problems, p => p.Contains("set, max ou min", StringComparison.Ordinal));
    }

    [Fact]
    public void A_text_without_its_english_fallback_is_refused()
    {
        const string json = """
            { "standard": 1, "id": "texts", "name": "t", "version": "1",
              "patches": [ { "kind": "fmg", "bundle": "menu", "fmg": 30, "texts": { "1": { "frafr": "Bonjour" } } } ] }
            """;

        var error = Assert.Throws<BbmodException>(() => ModManifest.Parse(json));

        Assert.Contains("engus", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("9980", 9980, 9980)]
    [InlineData("72100960-72100979", 72100960, 72100979)]
    [InlineData(" 1 - 2 ", 1, 2)]
    public void Ranges_parse(string text, long first, long last) => Assert.Equal(new IdRange(first, last), IdRange.Parse(text));

    [Theory]
    [InlineData("5-1")]
    [InlineData("a")]
    [InlineData("-3")]
    public void Bad_ranges_are_refused(string text) => Assert.Throws<BbmodException>(() => IdRange.Parse(text));

    [Fact]
    public void Ranges_overlap_on_any_shared_id()
    {
        Assert.True(new IdRange(1, 10).Overlaps(new IdRange(10, 20)));
        Assert.False(new IdRange(1, 9).Overlaps(new IdRange(10, 20)));
    }
}
