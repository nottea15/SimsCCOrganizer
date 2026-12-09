using System.Buffers.Binary;

namespace SimsModManager.Core.Packages;

/// <summary>Recognizes the image formats thumbnails come in, by their first and last bytes, and reads their size.</summary>
public static class ImageFormat
{
    private static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    // Every PNG ends with an empty IEND chunk: length 0, "IEND", then its CRC.
    private static ReadOnlySpan<byte> PngEnd => [0, 0, 0, 0, 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82];

    public static bool IsPng(ReadOnlySpan<byte> data) => data.StartsWith(PngSignature);

    public static bool IsJpeg(ReadOnlySpan<byte> data) => data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF;

    /// <summary>
    /// True when the bytes are a whole PNG or JPEG: right start and right end. A cache file cut short by a crash
    /// fails this, so it's re-created instead of shown half-drawn.
    /// </summary>
    public static bool IsComplete(ReadOnlySpan<byte> data) =>
        (IsPng(data) && data.EndsWith(PngEnd)) ||
        (IsJpeg(data) && data.Length >= 4 && data[^2] == 0xFF && data[^1] == 0xD9);
    /// <summary>
    /// The pixel size a PNG or JPEG declares, read from its header without decoding it. Thumbnails come from
    /// untrusted packages: a few compressed kilobytes can declare 30000×30000 pixels, which a decoder would try to
    /// allocate, so callers check this first.
    /// </summary>
    public static bool TryGetSize(ReadOnlySpan<byte> data, out int width, out int height)
    {
        width = height = 0;
        if (IsPng(data))
        {
            // The IHDR chunk always comes first: length, "IHDR", then width and height, big-endian.
            if (data.Length < 24)
            {
                return false;
            }

            width = (int)Math.Min(BinaryPrimitives.ReadUInt32BigEndian(data[16..]), int.MaxValue);
            height = (int)Math.Min(BinaryPrimitives.ReadUInt32BigEndian(data[20..]), int.MaxValue);
            return true;
        }

        if (!IsJpeg(data))
        {
            return false;
        }

        // Walk the segments (FF marker, 2-byte length) to the frame header; Sims 4 puts its alpha block before it.
        var i = 2;
        while (i + 4 <= data.Length)
        {
            if (data[i] != 0xFF)
            {
                return false;
            }

            var marker = data[i + 1];
            if (marker == 0xFF)
            {
                i++; // fill byte
                continue;
            }

            if (marker is 0xD9 or 0xDA)
            {
                return false; // end of image, or image data, before any frame header
            }

            var length = BinaryPrimitives.ReadUInt16BigEndian(data[(i + 2)..]);
            if (length < 2)
            {
                return false;
            }

            // SOF0–SOF15 hold the size; C4 (Huffman tables), C8 (reserved) and CC (arithmetic coding) don't.
            if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
            {
                if (i + 9 > data.Length)
                {
                    return false;
                }

                height = BinaryPrimitives.ReadUInt16BigEndian(data[(i + 5)..]);
                width = BinaryPrimitives.ReadUInt16BigEndian(data[(i + 7)..]);
                return true;
            }

            i += 2 + length;
        }

        return false;
    }
}
