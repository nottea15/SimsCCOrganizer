using System.Buffers.Binary;
using System.IO.Compression;
using System.IO.Hashing;
using System.Text;
using LlamaLogic.Packages.Formats;

namespace SimsModManager.TestKit;

/// <summary>
/// Real, decodable images for synthetic packages: a solid-color PNG written by hand (no imaging library needed),
/// and the game's "JPEG plus alpha" thumbnail format made from it by LlamaLogic, the same way Sims 4 Studio does.
/// </summary>
public static class TestImages
{
    public static byte[] Png(int width, int height, byte r, byte g, byte b, byte a = 255)
    {
        // Raw scanlines: a filter byte (0 = none) and then RGBA pixels.
        var raw = new byte[height * (1 + (width * 4))];
        for (var y = 0; y < height; y++)
        {
            var row = y * (1 + (width * 4));
            for (var x = 0; x < width; x++)
            {
                var p = row + 1 + (x * 4);
                (raw[p], raw[p + 1], raw[p + 2], raw[p + 3]) = (r, g, b, a);
            }
        }

        return EncodePng(width, height, raw);
    }

    // Raw RGBA scanlines, each starting with filter byte 0, into a PNG file.
    private static byte[] EncodePng(int width, int height, byte[] raw)
    {
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            zlib.Write(raw);
        }

        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8; // bit depth
        header[9] = 6; // color type: RGBA

        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        WriteChunk(png, "IHDR", header);
        WriteChunk(png, "IDAT", compressed.ToArray());
        WriteChunk(png, "IEND", []);
        return png.ToArray();
    }

    /// <summary>
    /// A colour swatch: a soft vertical gradient from <paramref name="top"/> to <paramref name="bottom"/> with faint
    /// diagonal stripes, like a fabric sample. For sample libraries that should look like CC without being anyone's CC.
    /// </summary>
    public static byte[] Swatch(int width, int height, (byte R, byte G, byte B) top, (byte R, byte G, byte B) bottom)
    {
        var raw = new byte[height * (1 + (width * 4))];
        for (var y = 0; y < height; y++)
        {
            var t = height == 1 ? 0 : (double)y / (height - 1);
            var row = y * (1 + (width * 4));
            for (var x = 0; x < width; x++)
            {
                var stripe = ((x + y) / 6 % 2 == 0) ? 1.0 : 0.94;
                var p = row + 1 + (x * 4);
                raw[p] = Mix(top.R, bottom.R, t, stripe);
                raw[p + 1] = Mix(top.G, bottom.G, t, stripe);
                raw[p + 2] = Mix(top.B, bottom.B, t, stripe);
                raw[p + 3] = 255;
            }
        }

        return EncodePng(width, height, raw);

        static byte Mix(byte a, byte b, double t, double shade) => (byte)Math.Clamp(((a * (1 - t)) + (b * t)) * shade, 0, 255);
    }

    /// <summary>A thumbnail in the format the game stores: JPEG color data with the alpha channel in an extra block.</summary>
    public static byte[] TranslucentJpeg(int width, int height, byte r, byte g, byte b) =>
        Ts4TranslucentJointPhotographicExpertsGroupImage.ConvertPngToTranslucentJpeg(Png(width, height, r, g, b)).ToArray();

    private static void WriteChunk(Stream stream, string type, byte[] data)
    {
        var typeBytes = Encoding.ASCII.GetBytes(type);
        Span<byte> number = stackalloc byte[4];

        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        stream.Write(number);
        stream.Write(typeBytes);
        stream.Write(data);

        var crc = new Crc32();
        crc.Append(typeBytes);
        crc.Append(data);
        BinaryPrimitives.WriteUInt32BigEndian(number, crc.GetCurrentHashAsUInt32());
        stream.Write(number);
    }
}
