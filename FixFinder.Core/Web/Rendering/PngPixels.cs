using System.Buffers.Binary;
using System.IO.Compression;

namespace FixFinder.Core.Web.Rendering;

/// <summary>A picture's pixels: its width, its height, and four bytes - red, green, blue, alpha - for each pixel, row by row.</summary>
public sealed record Pixels(int Width, int Height, byte[] Rgba);

/// <summary>Where two pictures of the same size differ: how many pixels, and the box they lie in, its right and bottom included.</summary>
public sealed record PixelsChanged(int Count, int Left, int Top, int Right, int Bottom);

/// <summary>
/// Reads the PNG pictures a Chromium browser takes of a page - 8 bits a channel, red-green-blue with or without alpha, not
/// interlaced - and compares two of them pixel by pixel. Any other PNG is not read.
/// </summary>
public static class PngPixels
{
    private static readonly byte[] Signature = [137, 80, 78, 71, 13, 10, 26, 10];

    /// <summary>The picture's pixels, or null when it is not a PNG of the kind read.</summary>
    public static Pixels? Read(byte[] png)
    {
        if (png.Length < Signature.Length || !png.AsSpan(0, Signature.Length).SequenceEqual(Signature)) return null;

        int width = 0, height = 0, channels = 0;
        using var compressed = new MemoryStream();
        for (var at = Signature.Length; at + 8 <= png.Length;)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(at));
            var kind = System.Text.Encoding.ASCII.GetString(png, at + 4, 4);
            if (length < 0 || at + 12 + length > png.Length) return null;
            var data = png.AsSpan(at + 8, length);

            switch (kind)
            {
                case "IHDR":
                    width = BinaryPrimitives.ReadInt32BigEndian(data);
                    height = BinaryPrimitives.ReadInt32BigEndian(data[4..]);
                    var (bitDepth, colourType, interlace) = (data[8], data[9], data[12]);
                    if (bitDepth != 8 || interlace != 0) return null;
                    channels = colourType switch { 2 => 3, 6 => 4, _ => 0 };
                    if (channels == 0 || width <= 0 || height <= 0) return null;
                    break;
                case "IDAT":
                    compressed.Write(data);
                    break;
                case "IEND":
                    at = png.Length;
                    continue;
            }

            at += 12 + length;
        }

        if (channels == 0) return null;
        compressed.Position = 0;
        var rowLength = width * channels;
        var filtered = new byte[(rowLength + 1) * height];
        try
        {
            using var inflating = new ZLibStream(compressed, CompressionMode.Decompress);
            inflating.ReadExactly(filtered);
        }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException)
        {
            return null;
        }

        var rows = Unfilter(filtered, rowLength, height, channels);
        if (rows is null) return null;

        var rgba = new byte[width * height * 4];
        for (var pixel = 0; pixel < width * height; pixel++)
        {
            rgba[pixel * 4] = rows[pixel * channels];
            rgba[pixel * 4 + 1] = rows[pixel * channels + 1];
            rgba[pixel * 4 + 2] = rows[pixel * channels + 2];
            rgba[pixel * 4 + 3] = channels == 4 ? rows[pixel * channels + 3] : (byte)255;
        }

        return new Pixels(width, height, rgba);
    }

    /// <summary>Undoes each row's PNG filter - none, sub, up, average or Paeth - giving the rows' bytes one after another, or null for a filter PNG has not.</summary>
    private static byte[]? Unfilter(byte[] filtered, int rowLength, int height, int channels)
    {
        var rows = new byte[rowLength * height];
        for (var row = 0; row < height; row++)
        {
            var filter = filtered[row * (rowLength + 1)];
            var from = row * (rowLength + 1) + 1;
            var to = row * rowLength;
            for (var column = 0; column < rowLength; column++)
            {
                int left = column >= channels ? rows[to + column - channels] : 0;
                int above = row > 0 ? rows[to - rowLength + column] : 0;
                int aboveLeft = row > 0 && column >= channels ? rows[to - rowLength + column - channels] : 0;
                int added = filter switch
                {
                    0 => 0,
                    1 => left,
                    2 => above,
                    3 => (left + above) / 2,
                    4 => Paeth(left, above, aboveLeft),
                    _ => -1,
                };
                if (added < 0) return null;
                rows[to + column] = (byte)(filtered[from + column] + added);
            }
        }

        return rows;
    }

    /// <summary>PNG's Paeth predictor: whichever of left, above and above-left is nearest to left + above - above-left.</summary>
    private static int Paeth(int left, int above, int aboveLeft)
    {
        var estimate = left + above - aboveLeft;
        var (toLeft, toAbove, toAboveLeft) = (Math.Abs(estimate - left), Math.Abs(estimate - above), Math.Abs(estimate - aboveLeft));
        if (toLeft <= toAbove && toLeft <= toAboveLeft) return left;
        return toAbove <= toAboveLeft ? above : aboveLeft;
    }

    /// <summary>Where two pictures differ, pixel by pixel - null when they are the same, or are not the same size, as then no pixel lines up with one.</summary>
    public static PixelsChanged? Compare(Pixels before, Pixels now)
    {
        if (before.Width != now.Width || before.Height != now.Height) return null;

        int changed = 0, left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1;
        for (var y = 0; y < now.Height; y++)
        {
            for (var x = 0; x < now.Width; x++)
            {
                var at = (y * now.Width + x) * 4;
                if (before.Rgba.AsSpan(at, 4).SequenceEqual(now.Rgba.AsSpan(at, 4))) continue;
                changed++;
                (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x), Math.Max(bottom, y));
            }
        }

        return changed == 0 ? null : new PixelsChanged(changed, left, top, right, bottom);
    }
}
