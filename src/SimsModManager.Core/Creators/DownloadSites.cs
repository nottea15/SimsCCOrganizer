using System.Collections.Frozen;

namespace SimsModManager.Core.Creators;

/// <summary>
/// The sites Sims 4 CC is downloaded from, and where each puts the creator's name in its URLs. Pure data plus
/// small parsers; an unknown site is reported by its host name.
/// </summary>
public static class DownloadSites
{
    public const string Patreon = "Patreon";
    public const string TheSimsResource = "The Sims Resource";
    public const string Tumblr = "Tumblr";
    public const string CurseForge = "CurseForge";

    /// <summary>The site a URL belongs to, and the creator if the URL names one.</summary>
    public readonly record struct Result(string? Site, string? Creator, string? CreatorUrl);

    // Path segments that are site pages, not people: patreon.com/posts/…, ko-fi.com/s/…
    private static readonly FrozenSet<string> PatreonPages = Set("posts", "join", "user", "file", "m", "login", "home",
        "search", "collection", "messages", "settings", "checkout", "api", "signup", "explore", "notifications", "membership",
        "bepatronconfirm", "policy", "about", "c", "cw", "pledge");
    private static readonly FrozenSet<string> TumblrPages = Set("dashboard", "tagged", "search", "post", "explore", "login",
        "register", "settings", "likes", "inbox", "blog", "communities", "following", "help", "policy");
    private static readonly FrozenSet<string> TumblrHosts = Set("www", "media", "assets", "api", "va", "static", "64");
    private static readonly FrozenSet<string> KoFiPages = Set("s", "post", "home", "shop", "album", "explore", "manage",
        "account", "i", "summary", "settings");

    /// <summary>Hosts that only store files: they tell the site, never the creator.</summary>
    private static readonly (string Domain, string Site)[] FileHosts =
    [
        ("patreonusercontent.com", Patreon), ("simfileshare.net", "SimFileShare"), ("modthesims.info", "Mod The Sims"),
        ("forgecdn.net", CurseForge), ("drive.google.com", "Google Drive"), ("drive.usercontent.google.com", "Google Drive"),
        ("docs.google.com", "Google Drive"), ("mediafire.com", "MediaFire"), ("dropbox.com", "Dropbox"),
        ("dropboxusercontent.com", "Dropbox"), ("mega.nz", "MEGA"), ("sims4studio.com", "Sims 4 Studio"),
        ("box.com", "Box"), ("simsdom.com", "Simsdom"), ("thesims.com", "The Sims Gallery"),
    ];

    public static Result Identify(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        var host = uri.IdnHost.ToLowerInvariant();
        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString).ToArray();
        var first = segments.ElementAtOrDefault(0);

        if (IsDomain(host, "patreon.com"))
        {
            var name = first is "c" or "cw" ? segments.ElementAtOrDefault(1) : first;
            return Named(Patreon, name, PatreonPages, n => $"patreon.com/{n}");
        }

        if (IsDomain(host, "thesimsresource.com"))
        {
            var name = first is "members" or "artists" ? segments.ElementAtOrDefault(1) : null;
            return Named(TheSimsResource, name, FrozenSet<string>.Empty, n => $"thesimsresource.com/{first}/{n}");
        }

        if (IsDomain(host, "tumblr.com"))
        {
            var sub = Subdomain(host, "tumblr.com");
            return sub is not null && !TumblrHosts.Contains(sub) && !sub.EndsWith(".media", StringComparison.Ordinal)
                ? Named(Tumblr, sub, FrozenSet<string>.Empty, n => $"{n}.tumblr.com")
                : Named(Tumblr, sub is null or "www" ? first : null, TumblrPages, n => $"tumblr.com/{n}");
        }

        if (IsDomain(host, "curseforge.com"))
        {
            var name = first == "members" ? segments.ElementAtOrDefault(1) : null;
            return Named(CurseForge, name, FrozenSet<string>.Empty, n => $"curseforge.com/members/{n}");
        }

        if (IsDomain(host, "itch.io"))
        {
            return Named("itch.io", Subdomain(host, "itch.io"), TumblrHosts, n => $"{n}.itch.io");
        }

        if (IsDomain(host, "ko-fi.com"))
        {
            return Named("Ko-fi", first, KoFiPages, n => $"ko-fi.com/{n}");
        }

        foreach (var (domain, site) in FileHosts)
        {
            if (IsDomain(host, domain))
            {
                return new Result(site, null, null);
            }
        }

        return new Result(host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host, null, null);
    }

    private static Result Named(string site, string? name, FrozenSet<string> pages, Func<string, string> url) =>
        string.IsNullOrWhiteSpace(name) || pages.Contains(name)
            ? new Result(site, null, null)
            : new Result(site, name, url(name));

    private static bool IsDomain(string host, string domain) =>
        host == domain || host.EndsWith("." + domain, StringComparison.Ordinal);

    /// <summary>"simstrouble" for "simstrouble.tumblr.com"; null for the bare domain.</summary>
    private static string? Subdomain(string host, string domain) =>
        host.Length > domain.Length + 1 ? host[..^(domain.Length + 1)] : null;

    private static FrozenSet<string> Set(params string[] values) => values.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
}
