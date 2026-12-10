using SimsModManager.Core.Files;

namespace SimsModManager.Core.Creators;

/// <summary>
/// Where a file came from, read from its <see cref="ZoneInfo"/>: the download site ("Patreon"), the creator when
/// the URL names one ("patreon.com/simstrouble"), and the local archive it was extracted from, if any.
/// </summary>
/// <param name="Site">Display name of the site, or null when only the archive is known.</param>
/// <param name="Creator">The creator named in the URL, e.g. the Tumblr subdomain.</param>
/// <param name="CreatorUrl">Short form of the URL that named the creator, for evidence ("patreon.com/simstrouble").</param>
/// <param name="ArchivePath">The zip (or other archive) Explorer extracted the file from.</param>
public sealed record DownloadSource(string? Site, string? Creator, string? CreatorUrl, string? ArchivePath)
{
    /// <summary>Groups files extracted from one archive (or downloaded from one URL): case-insensitive.</summary>
    public string? ArchiveKey => ArchivePath?.ToUpperInvariant();

    /// <summary>The archive's file name without extension ("pixelpeach_set"), for name signals.</summary>
    public string? ArchiveName => ArchivePath is null ? null : CreatorNames.FileNameWithoutExtension(ArchivePath);

    public static DownloadSource? From(ZoneInfo? zone)
    {
        if (zone is null)
        {
            return null;
        }

        var archive = LocalPath(zone.ReferrerUrl) ?? LocalPath(zone.HostUrl);
        var pages = new[] { WebUri(zone.ReferrerUrl), WebUri(zone.HostUrl) }.OfType<Uri>().ToList();

        string? site = null, creator = null, creatorUrl = null;
        foreach (var uri in pages)
        {
            var known = DownloadSites.Identify(uri);
            site ??= known.Site;
            if (creator is null && known.Creator is { } name && CreatorNames.IsPlausible(name))
            {
                creator = name;
                creatorUrl = known.CreatorUrl;
            }
        }

        return site is null && archive is null ? null : new DownloadSource(site, creator, creatorUrl, archive);
    }

    private static Uri? WebUri(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
            ? uri
            : null;

    /// <summary>"C:\Users\…\Downloads\set.zip", a UNC path or a file: URL: the archive Explorer extracted from.</summary>
    private static string? LocalPath(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        if (Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.IsFile)
        {
            return uri.LocalPath;
        }

        var isDrivePath = value.Length > 2 && char.IsAsciiLetter(value[0]) && value[1] == ':' && value[2] is '\\' or '/';
        return isDrivePath || value.StartsWith(@"\\", StringComparison.Ordinal) ? value : null;
    }
}
