using System.Buffers.Binary;

namespace SimsModManager.Core.Packages;

/// <summary>
/// Reads the name key of a Build/Buy Object Catalog (COBJ) resource. Layout per s4pe's ObjectCatalogResource:
/// u32 version, then the CatalogCommon block, which starts u32 commonBlockVersion, u32 nameHash.
/// The key isn't validated here: the caller looks it up in the package's string tables, and a key that isn't
/// there is simply ignored.
/// </summary>
public static class ObjectCatalogReader
{
    public static bool TryReadNameKey(ReadOnlySpan<byte> data, out uint nameKey)
    {
        nameKey = 0;
        if (data.Length < 12)
        {
            return false;
        }

        nameKey = BinaryPrimitives.ReadUInt32LittleEndian(data[8..]);
        return true;
    }
}
