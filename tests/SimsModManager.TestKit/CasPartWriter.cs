using System.Buffers.Binary;
using System.Text;

namespace SimsModManager.TestKit;

/// <summary>
/// Writes a minimal CAS Part resource: the header fields up to and including BodyType, laid out the way
/// Core's CasPartReader expects for the given version. NOTE: this mirrors the reader, so it proves the reader
/// is internally consistent, not that it matches the game. Real CC files (tests/fixtures/private) do that.
/// </summary>
public static class CasPartWriter
{
    public const uint CurrentVersion = 46;

    public static byte[] Write(int bodyType, uint version = CurrentVersion, string name = "synthetic_cas_part", int tagCount = 3, uint titleKey = 0)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);

        w.Write(version);
        w.Write(0u);                    // TGI block offset (not needed by the reader)
        w.Write(0u);                    // preset count
        WriteBigEndianUnicode(w, name);
        w.Write(1.0f);                  // sortPriority
        w.Write((ushort)0);             // secondarySortIndex
        w.Write(0x1234u);               // propertyId
        w.Write(0u);                    // auralMaterialHash
        w.Write((byte)0);               // paramFlags
        if (version >= 39)
        {
            w.Write((byte)0);           // paramFlags2
        }

        w.Write(0ul);                   // excludePartFlags
        if (version >= 41)
        {
            w.Write(0ul);               // excludePartFlags2
        }

        if (version >= 37)
        {
            w.Write(0ul);               // excludeModifierRegionFlags (64-bit)
        }
        else
        {
            w.Write(0u);                // excludeModifierRegionFlags (32-bit)
        }

        w.Write((uint)tagCount);
        for (var i = 0; i < tagCount; i++)
        {
            w.Write((ushort)(i + 1));   // tag category
            if (version >= 37)
            {
                w.Write((uint)(100 + i));
            }
            else
            {
                w.Write((ushort)(100 + i));
            }
        }

        w.Write(0u);                    // simoleonPrice
        w.Write(titleKey);              // partTitleKey
        w.Write(0u);                    // partDescriptionKey
        if (version >= 43)
        {
            w.Write(0u);                // createDescriptionKey
        }

        w.Write((byte)0);               // uniqueTextureSpace
        w.Write(bodyType);
        w.Write(0);                     // bodySubType
        w.Write(0x3078u);               // ageGender (adult female, not read)
        w.Write(new byte[32]);          // padding standing in for the rest of the resource
        w.Flush();
        return ms.ToArray();
    }

    private static void WriteBigEndianUnicode(BinaryWriter w, string value)
    {
        var bytes = Encoding.BigEndianUnicode.GetBytes(value);
        var length = bytes.Length;
        do
        {
            var b = (byte)(length & 0x7F);
            length >>= 7;
            w.Write(length > 0 ? (byte)(b | 0x80) : b);
        }
        while (length > 0);

        w.Write(bytes);
    }

    /// <summary>Raw little-endian int, handy for hand-crafted corrupt buffers in tests.</summary>
    public static byte[] Int32Bytes(int value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
        return bytes;
    }
}
