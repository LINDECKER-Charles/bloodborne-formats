namespace Bloodborne.Formats;

/// <summary>
/// BC7 blocks (16 bytes for 4×4 RGBA pixels). Decoding covers the single-subset modes 4, 5 and 6 (the ones the game's
/// menu icons use); encoding writes mode 6 only, a valid BC7 block for any content.
/// </summary>
public static class Bc7
{
    public const int BlockSize = 16;

    private const int Pixels = 16;

    /// <summary>Alpha errors count more: an opaque edge read as 254 shows through, a colour off by one does not.</summary>
    private const int AlphaWeight = 4;
    private static readonly int[] Weights2 = [0, 21, 43, 64];
    private static readonly int[] Weights3 = [0, 9, 18, 27, 37, 46, 55, 64];
    private static readonly int[] Weights4 = [0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64];

    /// <param name="rgba">Pixels row by row, 4 bytes each.</param>
    /// <returns>The blocks row by row; edge blocks repeat the last row or column when a side is not a multiple of 4.</returns>
    public static byte[] Encode(ReadOnlySpan<byte> rgba, int width, int height)
    {
        CheckImage(rgba.Length, width, height);
        var (blocksWide, blocksHigh) = (Blocks(width), Blocks(height));
        var result = new byte[blocksWide * blocksHigh * BlockSize];
        Span<byte> pixels = stackalloc byte[Pixels * 4];
        for (var by = 0; by < blocksHigh; by++)
        {
            for (var bx = 0; bx < blocksWide; bx++)
            {
                for (var i = 0; i < Pixels; i++)
                {
                    var x = Math.Min((bx * 4) + (i % 4), width - 1);
                    var y = Math.Min((by * 4) + (i / 4), height - 1);
                    rgba.Slice(((y * width) + x) * 4, 4).CopyTo(pixels[(i * 4)..]);
                }

                EncodeMode6(pixels, result.AsSpan(((by * blocksWide) + bx) * BlockSize, BlockSize));
            }
        }

        return result;
    }

    /// <exception cref="NotSupportedException">A block uses a mode other than 4, 5 or 6.</exception>
    public static byte[] Decode(ReadOnlySpan<byte> blocks, int width, int height)
    {
        var (blocksWide, blocksHigh) = (Blocks(width), Blocks(height));
        if (blocks.Length != blocksWide * blocksHigh * BlockSize)
        {
            throw new ArgumentException($"{blocks.Length} bytes of blocks, {blocksWide * blocksHigh * BlockSize} expected for {width}×{height}.");
        }

        var rgba = new byte[width * height * 4];
        Span<byte> pixels = stackalloc byte[Pixels * 4];
        for (var by = 0; by < blocksHigh; by++)
        {
            for (var bx = 0; bx < blocksWide; bx++)
            {
                DecodeBlock(blocks.Slice(((by * blocksWide) + bx) * BlockSize, BlockSize), pixels);
                for (var i = 0; i < Pixels; i++)
                {
                    var (x, y) = ((bx * 4) + (i % 4), (by * 4) + (i / 4));
                    if (x < width && y < height)
                    {
                        pixels.Slice(i * 4, 4).CopyTo(rgba.AsSpan(((y * width) + x) * 4));
                    }
                }
            }
        }

        return rgba;
    }

    /// <param name="rgba">The block's 16 pixels, 64 bytes.</param>
    /// <exception cref="NotSupportedException">The block uses a mode other than 4, 5 or 6.</exception>
    public static void DecodeBlock(ReadOnlySpan<byte> block, Span<byte> rgba)
    {
        var bits = new BitReader(block);
        var mode = block[0] == 0 ? -1 : System.Numerics.BitOperations.TrailingZeroCount(block[0]);
        bits.Skip(mode + 1);
        Span<int> e0 = stackalloc int[4];
        Span<int> e1 = stackalloc int[4];
        Span<int> colorIndex = stackalloc int[Pixels];
        Span<int> alphaIndex = stackalloc int[Pixels];
        int[] colorWeights, alphaWeights;
        var rotation = 0;
        switch (mode)
        {
            case 4:
                rotation = bits.Read(2);
                var swapped = bits.Read(1) == 1;
                ReadEndpoints(ref bits, e0, e1, 3, 5, expand: true);
                ReadEndpoints(ref bits, e0[3..], e1[3..], 1, 6, expand: true);
                Span<int> two = stackalloc int[Pixels];
                Span<int> three = stackalloc int[Pixels];
                ReadIndices(ref bits, two, 2);
                ReadIndices(ref bits, three, 3);
                (swapped ? three : two).CopyTo(colorIndex);
                (swapped ? two : three).CopyTo(alphaIndex);
                (colorWeights, alphaWeights) = swapped ? (Weights3, Weights2) : (Weights2, Weights3);
                break;
            case 5:
                rotation = bits.Read(2);
                ReadEndpoints(ref bits, e0, e1, 3, 7, expand: true);
                ReadEndpoints(ref bits, e0[3..], e1[3..], 1, 8, expand: true);
                ReadIndices(ref bits, colorIndex, 2);
                ReadIndices(ref bits, alphaIndex, 2);
                (colorWeights, alphaWeights) = (Weights2, Weights2);
                break;
            case 6:
                ReadEndpoints(ref bits, e0, e1, 4, 7, expand: false);
                var (p0, p1) = (bits.Read(1), bits.Read(1));
                for (var c = 0; c < 4; c++)
                {
                    (e0[c], e1[c]) = ((e0[c] << 1) | p0, (e1[c] << 1) | p1);
                }

                ReadIndices(ref bits, colorIndex, 4);
                colorIndex.CopyTo(alphaIndex);
                (colorWeights, alphaWeights) = (Weights4, Weights4);
                break;
            default:
                throw new NotSupportedException($"BC7 mode {mode} is not supported.");
        }

        for (var i = 0; i < Pixels; i++)
        {
            var pixel = rgba.Slice(i * 4, 4);
            for (var c = 0; c < 3; c++)
            {
                pixel[c] = (byte)Interpolate(e0[c], e1[c], colorWeights[colorIndex[i]]);
            }

            pixel[3] = (byte)Interpolate(e0[3], e1[3], alphaWeights[alphaIndex[i]]);
            if (rotation != 0)
            {
                (pixel[3], pixel[rotation - 1]) = (pixel[rotation - 1], pixel[3]);
            }
        }
    }

    /// <summary>Mode 6: one RGBA line of 16 colours (7-bit endpoints and a p-bit each), 4-bit indices.</summary>
    public static void EncodeMode6(ReadOnlySpan<byte> rgba, Span<byte> block)
    {
        Span<float> start = stackalloc float[4];
        Span<float> end = stackalloc float[4];
        InitialLine(rgba, start, end);

        Span<int> bestQ = stackalloc int[8];
        Span<int> bestIndex = stackalloc int[Pixels];
        Span<int> q = stackalloc int[8];
        Span<int> index = stackalloc int[Pixels];
        var (bestError, bestPbits) = (long.MaxValue, 0);
        for (var pass = 0; pass < 3; pass++)
        {
            for (var pbits = 0; pbits < 4; pbits++)
            {
                var (p0, p1) = (pbits & 1, pbits >> 1);
                for (var c = 0; c < 4; c++)
                {
                    q[c] = Quantize(start[c], p0);
                    q[c + 4] = Quantize(end[c], p1);
                }

                var error = Indices(rgba, q, p0, p1, index);
                if (error < bestError)
                {
                    (bestError, bestPbits) = (error, pbits);
                    q.CopyTo(bestQ);
                    index.CopyTo(bestIndex);
                }
            }

            if (!Refine(rgba, bestIndex, start, end))
            {
                break;
            }
        }

        Write(block, bestQ, bestPbits & 1, bestPbits >> 1, bestIndex);
    }

    private static void Write(Span<byte> block, ReadOnlySpan<int> q, int p0, int p1, Span<int> index)
    {
        Span<int> a = stackalloc int[4];
        Span<int> b = stackalloc int[4];
        q[..4].CopyTo(a);
        q[4..].CopyTo(b);
        if (index[0] >= 8)
        {
            // The first index is stored without its top bit: swap the ends so that it is 0.
            for (var c = 0; c < 4; c++)
            {
                (a[c], b[c]) = (b[c], a[c]);
            }

            (p0, p1) = (p1, p0);
            for (var i = 0; i < Pixels; i++)
            {
                index[i] = 15 - index[i];
            }
        }

        var bits = new BitWriter();
        bits.Write(1 << 6, 7);
        for (var c = 0; c < 4; c++)
        {
            bits.Write(a[c], 7);
            bits.Write(b[c], 7);
        }

        bits.Write(p0, 1);
        bits.Write(p1, 1);
        for (var i = 0; i < Pixels; i++)
        {
            bits.Write(index[i], i == 0 ? 3 : 4);
        }

        bits.CopyTo(block);
    }

    /// <summary>The principal axis of the block's colours, cut at the extreme projections.</summary>
    private static void InitialLine(ReadOnlySpan<byte> rgba, Span<float> start, Span<float> end)
    {
        Span<float> mean = stackalloc float[4];
        for (var i = 0; i < Pixels; i++)
        {
            for (var c = 0; c < 4; c++)
            {
                mean[c] += rgba[(i * 4) + c] / (float)Pixels;
            }
        }

        Span<float> covariance = stackalloc float[16];
        for (var i = 0; i < Pixels; i++)
        {
            for (var r = 0; r < 4; r++)
            {
                for (var c = 0; c < 4; c++)
                {
                    covariance[(r * 4) + c] += (rgba[(i * 4) + r] - mean[r]) * (rgba[(i * 4) + c] - mean[c]);
                }
            }
        }

        Span<float> axis = [1f, 1f, 1f, 1f];
        Span<float> next = stackalloc float[4];
        for (var iteration = 0; iteration < 8; iteration++)
        {
            next.Clear();
            for (var r = 0; r < 4; r++)
            {
                for (var c = 0; c < 4; c++)
                {
                    next[r] += covariance[(r * 4) + c] * axis[c];
                }
            }

            var length = MathF.Sqrt((next[0] * next[0]) + (next[1] * next[1]) + (next[2] * next[2]) + (next[3] * next[3]));
            if (length < 1e-6f)
            {
                break;
            }

            for (var c = 0; c < 4; c++)
            {
                axis[c] = next[c] / length;
            }
        }

        var (low, high) = (float.MaxValue, float.MinValue);
        for (var i = 0; i < Pixels; i++)
        {
            var t = 0f;
            for (var c = 0; c < 4; c++)
            {
                t += (rgba[(i * 4) + c] - mean[c]) * axis[c];
            }

            (low, high) = (MathF.Min(low, t), MathF.Max(high, t));
        }

        for (var c = 0; c < 4; c++)
        {
            start[c] = Math.Clamp(mean[c] + (axis[c] * low), 0f, 255f);
            end[c] = Math.Clamp(mean[c] + (axis[c] * high), 0f, 255f);
        }
    }

    /// <summary>Least-squares endpoints for the chosen indices; false when they cannot move.</summary>
    private static bool Refine(ReadOnlySpan<byte> rgba, ReadOnlySpan<int> index, Span<float> start, Span<float> end)
    {
        float aa = 0, ab = 0, bb = 0;
        Span<float> xa = stackalloc float[4];
        Span<float> xb = stackalloc float[4];
        for (var i = 0; i < Pixels; i++)
        {
            var t = Weights4[index[i]] / 64f;
            var s = 1f - t;
            (aa, ab, bb) = (aa + (s * s), ab + (s * t), bb + (t * t));
            for (var c = 0; c < 4; c++)
            {
                xa[c] += s * rgba[(i * 4) + c];
                xb[c] += t * rgba[(i * 4) + c];
            }
        }

        var determinant = (aa * bb) - (ab * ab);
        if (MathF.Abs(determinant) < 1e-6f)
        {
            return false;
        }

        for (var c = 0; c < 4; c++)
        {
            start[c] = Math.Clamp(((bb * xa[c]) - (ab * xb[c])) / determinant, 0f, 255f);
            end[c] = Math.Clamp(((aa * xb[c]) - (ab * xa[c])) / determinant, 0f, 255f);
        }

        return true;
    }

    /// <summary>The nearest of the 16 colours for each pixel; returns the block's squared error.</summary>
    private static long Indices(ReadOnlySpan<byte> rgba, ReadOnlySpan<int> q, int p0, int p1, Span<int> index)
    {
        Span<int> palette = stackalloc int[Weights4.Length * 4];
        for (var w = 0; w < Weights4.Length; w++)
        {
            for (var c = 0; c < 4; c++)
            {
                palette[(w * 4) + c] = Interpolate((q[c] << 1) | p0, (q[c + 4] << 1) | p1, Weights4[w]);
            }
        }

        long total = 0;
        for (var i = 0; i < Pixels; i++)
        {
            var (best, bestError) = (0, int.MaxValue);
            for (var w = 0; w < Weights4.Length; w++)
            {
                var error = 0;
                for (var c = 0; c < 4; c++)
                {
                    var d = rgba[(i * 4) + c] - palette[(w * 4) + c];
                    error += d * d * (c == 3 ? AlphaWeight : 1);
                }

                if (error < bestError)
                {
                    (best, bestError) = (w, error);
                }
            }

            index[i] = best;
            total += bestError;
        }

        return total;
    }

    private static int Quantize(float value, int pbit) => Math.Clamp((int)MathF.Round((value - pbit) / 2f), 0, 127);

    private static int Interpolate(int e0, int e1, int weight) => (((64 - weight) * e0) + (weight * e1) + 32) >> 6;

    /// <param name="expand">Widen to 8 bits by repeating the top bits (mode 6 widens with its p-bits instead).</param>
    private static void ReadEndpoints(ref BitReader bits, scoped Span<int> e0, scoped Span<int> e1, int channels, int width, bool expand)
    {
        for (var c = 0; c < channels; c++)
        {
            (e0[c], e1[c]) = (bits.Read(width), bits.Read(width));
            if (expand)
            {
                (e0[c], e1[c]) = (Expand(e0[c], width), Expand(e1[c], width));
            }
        }
    }

    private static int Expand(int value, int width) => width >= 8 ? value : (value << (8 - width)) | (value >> ((2 * width) - 8));

    private static void ReadIndices(ref BitReader bits, scoped Span<int> index, int width)
    {
        for (var i = 0; i < Pixels; i++)
        {
            index[i] = bits.Read(i == 0 ? width - 1 : width);
        }
    }

    private static int Blocks(int pixels) => (pixels + 3) / 4;

    private static void CheckImage(int length, int width, int height)
    {
        if (width <= 0 || height <= 0 || length != width * height * 4)
        {
            throw new ArgumentException($"{length} bytes for a {width}×{height} RGBA image.");
        }
    }

    private ref struct BitReader(ReadOnlySpan<byte> block)
    {
        private readonly ReadOnlySpan<byte> _block = block;
        private int _position;

        public void Skip(int count) => _position += count;

        public int Read(int count)
        {
            var value = 0;
            for (var i = 0; i < count; i++, _position++)
            {
                value |= ((_block[_position >> 3] >> (_position & 7)) & 1) << i;
            }

            return value;
        }
    }

    private ref struct BitWriter
    {
        private UInt128 _bits;
        private int _position;

        public void Write(int value, int count)
        {
            _bits |= (UInt128)(uint)(value & ((1 << count) - 1)) << _position;
            _position += count;
        }

        public readonly void CopyTo(Span<byte> block)
        {
            for (var i = 0; i < BlockSize; i++)
            {
                block[i] = (byte)(_bits >> (i * 8));
            }
        }
    }
}
