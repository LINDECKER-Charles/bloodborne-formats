using Bloodborne.Tests;

namespace Bloodborne.Formats.Tests;

public class TextureTests
{
    private static string MenuFolder(GameInstall game) => Path.Combine(game.Root, GamePaths.DataFolder, "menu");

    [Fact]
    public void The_game_menu_texture_packs_read_and_write_back_byte_for_byte()
    {
        var game = TestGame.Require();
        var packs = Directory.GetFiles(MenuFolder(game), "*.tpf.dcx");
        Assert.NotEmpty(packs);

        foreach (var pack in packs)
        {
            var body = Dcx.Decompress(File.ReadAllBytes(pack)).Body;

            Assert.True(body.AsSpan().SequenceEqual(Tpf.Read(body).Write()), Path.GetFileName(pack));
        }
    }

    [Fact]
    public void Icons_untile_and_tile_back_to_their_bytes_and_decode()
    {
        var game = TestGame.Require();
        foreach (var icon in Directory.GetFiles(MenuFolder(game), "menu_knowledge_*.tpf.dcx").Take(40))
        {
            var texture = Tpf.Read(Dcx.Decompress(File.ReadAllBytes(icon)).Body).Textures.Single();
            var (wide, high) = ((texture.Width + 3) / 4, (texture.Height + 3) / 4);

            var linear = Ps4Tiling.Untile2D(texture.Data, wide, high, Bc7.BlockSize);

            Assert.True(texture.Data.AsSpan().SequenceEqual(Ps4Tiling.Tile2D(linear, wide, high, Bc7.BlockSize)), Path.GetFileName(icon));
            Assert.Equal(texture.Width * texture.Height * 4, Bc7.Decode(linear, texture.Width, texture.Height).Length);
        }
    }

    [Fact]
    public void Tiling_pads_to_8_blocks_with_zeros_and_keeps_every_block()
    {
        const int wide = 10;
        const int high = 3;
        var linear = Enumerable.Range(1, wide * high).Select(i => (byte)i).ToArray();

        var tiled = Ps4Tiling.Tile2D(linear, wide, high, 1);

        Assert.Equal(16 * 8, tiled.Length);
        Assert.Equal(linear.Order(), tiled.Where(b => b != 0).Order());
        Assert.Equal([1, 2, 11, 12, 3, 4, 13, 14], tiled[..8]);
        Assert.Equal(linear, Ps4Tiling.Untile2D(tiled, wide, high, 1));
    }

    [Fact]
    public void Encoded_blocks_decode_close_to_the_source()
    {
        const int size = 64;
        var rgba = new byte[size * size * 4];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var pixel = rgba.AsSpan(((y * size) + x) * 4, 4);
                (pixel[0], pixel[1], pixel[2], pixel[3]) = ((byte)(x * 4), (byte)(y * 4), (byte)((x * y) % 256), (byte)(x < 8 ? 0 : 255 - (y * 2)));
            }
        }

        var decoded = Bc7.Decode(Bc7.Encode(rgba, size, size), size, size);

        var error = rgba.Zip(decoded, (a, b) => (double)(a - b) * (a - b)).Average();
        Assert.True(10 * Math.Log10(255 * 255 / error) > 35, $"PSNR too low (mean squared error {error:F2}).");
        Assert.True(rgba.Zip(decoded).All(p => Math.Abs(p.First - p.Second) <= 48));
    }

    [Fact]
    public void A_flat_block_encodes_to_mode_6_within_one_step()
    {
        var rgba = Enumerable.Repeat<byte[]>([20, 200, 100, 255], 16).SelectMany(p => p).ToArray();
        var block = new byte[Bc7.BlockSize];

        Bc7.EncodeMode6(rgba, block);

        Assert.Equal(1 << 6, block[0] & 0x7F);
        var decoded = new byte[64];
        Bc7.DecodeBlock(block, decoded);
        Assert.All(rgba.Zip(decoded), p => Assert.InRange(p.First - p.Second, -1, 1));
        Assert.All(decoded.Where((_, i) => i % 4 == 3), alpha => Assert.Equal(255, alpha));
    }
}
