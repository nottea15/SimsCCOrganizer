using System.Buffers.Binary;
using SimsModManager.Core.Classification;

namespace SimsModManager.Core.Packages;

/// <summary>
/// Reads just enough of a CAS Part (CASP) resource to get its BodyType. The layout before BodyType changed
/// across game versions, so each optional field is gated on the resource version (layout per s4pe's
/// CASPartResource). VERIFY on real files: if the parsed body type isn't plausible we report failure
/// rather than guess, and the file is classified as CAS with subcategory Other.
/// </summary>
public static class CasPartReader
{
    public static bool TryReadBodyType(ReadOnlySpan<byte> data, out int bodyType)
    {
        bodyType = 0;
        var r = new SpanReader(data);

        if (!TryReadUpToTitle(ref r, out var version, out _))
        {
            return false;
        }

        if (!r.Skip(4))                         // partDescriptionKey
        {
            return false;
        }

        if (version >= 43 && !r.Skip(4))        // createDescriptionKey
        {
            return false;
        }

        if (!r.Skip(1) ||                       // uniqueTextureSpace
            !r.TryInt32(out var value) ||
            !BodyTypes.IsPlausible(value))
        {
            return false;
        }

        bodyType = value;
        return true;
    }

    /// <summary>
    /// The string-table key of the item's in-game name ("partTitleKey"). Not validated here: the caller looks it up
    /// in the package's string tables, and a key that isn't there is simply ignored.
    /// </summary>
    public static bool TryReadTitleKey(ReadOnlySpan<byte> data, out uint titleKey)
    {
        var r = new SpanReader(data);
        return TryReadUpToTitle(ref r, out _, out titleKey);
    }

    /// <summary>Walks the header up to and including partTitleKey.</summary>
    private static bool TryReadUpToTitle(ref SpanReader r, out uint version, out uint titleKey)
    {
        titleKey = 0;
        if (!r.TryUInt32(out version) ||
            !r.Skip(4) ||                       // offset to the TGI block
            !r.TryUInt32(out var presetCount) ||
            presetCount != 0 ||                 // CC never has presets here; non-zero means a layout we don't know
            !r.SkipBigEndianUnicodeString() ||  // internal name
            !r.Skip(4 + 2 + 4 + 4 + 1))         // sortPriority f32, secondarySortIndex u16, propertyId u32, auralMaterialHash u32, paramFlags u8
        {
            return false;
        }

        if (version >= 39 && !r.Skip(1))        // paramFlags2
        {
            return false;
        }

        if (!r.Skip(8))                         // excludePartFlags
        {
            return false;
        }

        if (version >= 41 && !r.Skip(8))        // excludePartFlags2
        {
            return false;
        }

        if (!r.Skip(version >= 37 ? 8 : 4))     // excludeModifierRegionFlags (widened in v37)
        {
            return false;
        }

        if (!r.TryUInt32(out var tagCount) || tagCount > 10_000 ||
            !r.Skip((int)tagCount * (version >= 37 ? 6 : 4)))   // tags: u16 category + u32 (v37+) or u16 value
        {
            return false;
        }

        return r.Skip(4) &&                     // simoleonPrice
            r.TryUInt32(out titleKey);          // partTitleKey
    }

    /// <summary>Bounds-checked little-endian reader over a span. Never throws on short/garbage input.</summary>
    private ref struct SpanReader(ReadOnlySpan<byte> data)
    {
        private readonly ReadOnlySpan<byte> _data = data;
        private int _pos;

        public bool Skip(int count)
        {
            if (count < 0 || _pos + count > _data.Length)
            {
                return false;
            }

            _pos += count;
            return true;
        }

        public bool TryUInt32(out uint value)
        {
            value = 0;
            if (_pos + 4 > _data.Length)
            {
                return false;
            }

            value = BinaryPrimitives.ReadUInt32LittleEndian(_data[_pos..]);
            _pos += 4;
            return true;
        }

        public bool TryInt32(out int value)
        {
            var ok = TryUInt32(out var raw);
            value = unchecked((int)raw);
            return ok;
        }

        /// <summary>A 7-bit-encoded byte length followed by that many bytes of big-endian UTF-16.</summary>
        public bool SkipBigEndianUnicodeString()
        {
            var length = 0;
            for (var shift = 0; shift < 35; shift += 7)
            {
                if (_pos >= _data.Length)
                {
                    return false;
                }

                var b = _data[_pos++];
                length |= (b & 0x7F) << shift;
                if ((b & 0x80) == 0)
                {
                    return length <= 4096 && Skip(length);
                }
            }

            return false;
        }
    }
}
