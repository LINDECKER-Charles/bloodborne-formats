namespace Bloodborne.Formats;

/// <summary>
/// The block layout of compressed PS4 textures: the block grid is padded to a multiple of 8 on each side, cut into
/// 8×8-block tiles stored row by row, with the 64 blocks of a tile in Morton (Z) order.
/// </summary>
public static class Ps4Tiling
{
    private const int Tile = 8;

    /// <summary>Bytes of the stored (padded) texture.</summary>
    public static int TiledSize(int blocksWide, int blocksHigh, int bytesPerBlock) =>
        Padded(blocksWide) * Padded(blocksHigh) * bytesPerBlock;

    /// <param name="linear">Blocks row by row, <paramref name="blocksWide"/> × <paramref name="blocksHigh"/>.</param>
    /// <returns>The stored layout; padding blocks are zero.</returns>
    public static byte[] Tile2D(ReadOnlySpan<byte> linear, int blocksWide, int blocksHigh, int bytesPerBlock)
    {
        Check(linear.Length, blocksWide * blocksHigh * bytesPerBlock, "linear");
        var tiled = new byte[TiledSize(blocksWide, blocksHigh, bytesPerBlock)];
        for (var y = 0; y < blocksHigh; y++)
        {
            for (var x = 0; x < blocksWide; x++)
            {
                linear.Slice(((y * blocksWide) + x) * bytesPerBlock, bytesPerBlock)
                    .CopyTo(tiled.AsSpan(StoredIndex(x, y, blocksWide) * bytesPerBlock));
            }
        }

        return tiled;
    }

    /// <returns>Blocks row by row, padding dropped.</returns>
    public static byte[] Untile2D(ReadOnlySpan<byte> tiled, int blocksWide, int blocksHigh, int bytesPerBlock)
    {
        Check(tiled.Length, TiledSize(blocksWide, blocksHigh, bytesPerBlock), "tiled");
        var linear = new byte[blocksWide * blocksHigh * bytesPerBlock];
        for (var y = 0; y < blocksHigh; y++)
        {
            for (var x = 0; x < blocksWide; x++)
            {
                tiled.Slice(StoredIndex(x, y, blocksWide) * bytesPerBlock, bytesPerBlock)
                    .CopyTo(linear.AsSpan(((y * blocksWide) + x) * bytesPerBlock));
            }
        }

        return linear;
    }

    private static int StoredIndex(int x, int y, int blocksWide)
    {
        var tile = ((y / Tile) * (Padded(blocksWide) / Tile)) + (x / Tile);
        return (tile * Tile * Tile) + Morton(x % Tile, y % Tile);
    }

    private static int Morton(int x, int y)
    {
        var index = 0;
        for (var bit = 0; bit < 3; bit++)
        {
            index |= ((x >> bit) & 1) << (2 * bit);
            index |= ((y >> bit) & 1) << ((2 * bit) + 1);
        }

        return index;
    }

    private static int Padded(int blocks) => (blocks + Tile - 1) / Tile * Tile;

    private static void Check(int actual, int expected, string what)
    {
        if (actual != expected)
        {
            throw new ArgumentException($"The {what} texture has {actual} bytes, {expected} expected.");
        }
    }
}
