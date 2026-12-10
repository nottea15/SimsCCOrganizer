using LlamaLogic.Packages;

namespace SimsModManager.Core.Packages;

/// <summary>
/// Reads the parts of a package that only the details panel and the thumbnails need: the item's in-game name
/// and its catalog thumbnail. Reading resource bodies is much slower than the index, so the scan never does
/// this; it happens on demand, one file at a time. Both methods throw on unreadable or corrupt files; callers
/// treat that as "no name" / "no thumbnail".
/// </summary>
public static class PackageDetailsReader
{
    /// <summary>The item resources and string tables we read are small; anything bigger is a corrupt index entry.</summary>
    public const int MaxResourceBytes = 4 << 20; // 4 MiB

    /// <summary>Thumbnails wider or taller than this are refused: real ones are a few hundred pixels.</summary>
    public const int MaxThumbnailSide = 2048;

    /// <summary>
    /// The in-game name of the package's first CAS part or catalog object, from its own string tables
    /// (English first, then any language). Null when there's no item, no name key, or the key isn't in a string table.
    /// </summary>
    public static async Task<string?> ReadTitleAsync(string path, CancellationToken ct = default)
    {
        var opened = await PackageFile.OpenReadAsync(path, ct).ConfigureAwait(false);
        await using (opened.ConfigureAwait(false))
        {
            var package = opened.Package;
            var keys = await package.GetKeysAsync(cancellationToken: ct).ConfigureAwait(false);
            var nameKey = await ReadNameKeyAsync(package, keys, ct).ConfigureAwait(false);
            if (nameKey is null or 0)
            {
                return null;
            }

            // A string table's instance starts with its locale byte; 0x00 is English, which most CC ships.
            var tables = keys
                .Where(k => (uint)k.Type == ResourceTypes.StringTable)
                .OrderBy(k => k.FullInstance >> 56 == 0 ? 0 : 1);

            foreach (var key in tables)
            {
                if (!await IsReasonableSizeAsync(package, key, ct).ConfigureAwait(false))
                {
                    continue;
                }

                var table = await package.GetStringTableAsync(key, cancellationToken: ct).ConfigureAwait(false);
                var text = table.Get(nameKey.Value);
                if (!string.IsNullOrWhiteSpace(text))
                {
                    return text.Trim();
                }
            }

            return null;
        }
    }

    /// <summary>
    /// The package's catalog thumbnail as image bytes Skia can decode (PNG, or JPEG when the game's
    /// "JPEG plus alpha" format can't be converted). Prefers the thumbnail of the first CAS part or object, and
    /// the largest one for that item. Null when the package has no thumbnail.
    /// </summary>
    public static async Task<byte[]?> ReadThumbnailAsync(string path, CancellationToken ct = default)
    {
        var opened = await PackageFile.OpenReadAsync(path, ct).ConfigureAwait(false);
        await using (opened.ConfigureAwait(false))
        {
            var package = opened.Package;
            var keys = await package.GetKeysAsync(cancellationToken: ct).ConfigureAwait(false);
            var thumbnails = keys.Where(k => ResourceTypes.IsThumbnail((uint)k.Type)).ToList();
            if (thumbnails.Count == 0)
            {
                return null;
            }

            // Thumbnails share the instance of the item they show; pick that item's, else any.
            var item = keys.FirstOrDefault(k => (uint)k.Type is ResourceTypes.CasPart or ResourceTypes.ObjectCatalog);
            var forItem = thumbnails.Where(k => k.FullInstance == item.FullInstance).ToList();
            var candidates = forItem.Count > 0 ? forItem : thumbnails;

            ResourceKey? best = null;
            var bestSize = 0;
            foreach (var key in candidates)
            {
                var size = await package.GetSizeAsync(key, cancellationToken: ct).ConfigureAwait(false);
                if (size > bestSize && size <= MaxResourceBytes)
                {
                    (best, bestSize) = (key, size);
                }
            }

            if (best is not { } chosen)
            {
                return null;
            }

            var raw = await package.GetAsync(chosen, cancellationToken: ct).ConfigureAwait(false);
            if (!ImageFormat.TryGetSize(raw.Span, out var width, out var height) || width > MaxThumbnailSide || height > MaxThumbnailSide)
            {
                return null; // not an image we know, or too big to decode safely (nothing decodes it before this check)
            }

            if (ImageFormat.IsPng(raw.Span))
            {
                return raw.ToArray();
            }

            try
            {
                // Sims 4 stores thumbnails as a JPEG with its alpha channel in an extra block; this merges them.
                var png = await package.GetTranslucentJpegAsPngAsync(chosen, cancellationToken: ct).ConfigureAwait(false);
                return png.ToArray();
            }
            catch (Exception e) when (e is not OperationCanceledException && ImageFormat.IsJpeg(raw.Span))
            {
                // Not the translucent variant: a plain JPEG decodes fine as it is.
                return raw.ToArray();
            }
        }
    }

    private static async Task<uint?> ReadNameKeyAsync(DataBasePackedFile package, IReadOnlyList<ResourceKey> keys, CancellationToken ct)
    {
        foreach (var key in keys)
        {
            var type = (uint)key.Type;
            if (type is not (ResourceTypes.CasPart or ResourceTypes.ObjectCatalog) ||
                !await IsReasonableSizeAsync(package, key, ct).ConfigureAwait(false))
            {
                continue;
            }

            var data = await package.GetAsync(key, cancellationToken: ct).ConfigureAwait(false);
            var found = type == ResourceTypes.CasPart
                ? CasPartReader.TryReadTitleKey(data.Span, out var nameKey)
                : ObjectCatalogReader.TryReadNameKey(data.Span, out nameKey);

            // Only the first item counts: a pack's swatches all share one name.
            return found ? nameKey : null;
        }

        return null;
    }

    private static async Task<bool> IsReasonableSizeAsync(DataBasePackedFile package, ResourceKey key, CancellationToken ct)
    {
        var size = await package.GetSizeAsync(key, cancellationToken: ct).ConfigureAwait(false);
        return size is > 0 and <= MaxResourceBytes;
    }
}
