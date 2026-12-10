using System.Collections.Frozen;
using LlamaLogic.Packages;

namespace SimsModManager.Core.Packages;

/// <summary>
/// Opens a .package read-only and summarizes it. Only the index is read, plus the bodies of up to
/// <see cref="MaxCasPartsToRead"/> CAS parts, so even large CC packs inspect quickly.
/// Throws on unreadable/corrupt files; the scanner catches that and marks the file Corrupt.
/// </summary>
public static class PackageInspector
{
    /// <summary>A CAS pack usually holds one item in many swatches; sampling a few is enough to tell its body type.</summary>
    public const int MaxCasPartsToRead = 8;

    /// <summary>
    /// Real CASP bodies are a few KB. The size comes from the file's own index, which is untrusted: a corrupt
    /// entry can claim gigabytes and make the library allocate that much. Anything larger is skipped unread.
    /// </summary>
    public const int MaxCasPartBytes = 1 << 20; // 1 MiB

    public static async Task<PackageSummary> InspectAsync(string path, CancellationToken ct = default)
    {
        // `await using` = deterministic async cleanup (like try-with-resources); closes the file handle.
        var opened = await PackageFile.OpenReadAsync(path, ct).ConfigureAwait(false);
        await using (opened.ConfigureAwait(false))
        {
            var package = opened.Package;
            var keys = await package.GetKeysAsync(cancellationToken: ct).ConfigureAwait(false);

            var counts = new Dictionary<uint, int>();
            var tgis = new List<Tgi>(keys.Count);
            var casKeys = new List<ResourceKey>();

            foreach (var key in keys)
            {
                var type = (uint)key.Type;
                counts[type] = counts.GetValueOrDefault(type) + 1;
                tgis.Add(new Tgi(type, key.Group, key.FullInstance));

                if (type == ResourceTypes.CasPart && casKeys.Count < MaxCasPartsToRead)
                {
                    casKeys.Add(key);
                }
            }

            var bodyTypes = new Dictionary<int, int>();
            foreach (var key in casKeys)
            {
                ct.ThrowIfCancellationRequested();
                var size = await package.GetSizeAsync(key, cancellationToken: ct).ConfigureAwait(false);
                if (size is <= 0 or > MaxCasPartBytes)
                {
                    continue;
                }

                var data = await package.GetAsync(key, cancellationToken: ct).ConfigureAwait(false);
                if (CasPartReader.TryReadBodyType(data.Span, out var bodyType))
                {
                    bodyTypes[bodyType] = bodyTypes.GetValueOrDefault(bodyType) + 1;
                }
            }

            return new PackageSummary(keys.Count, counts.ToFrozenDictionary(), tgis, bodyTypes.ToFrozenDictionary());
        }
    }
}
