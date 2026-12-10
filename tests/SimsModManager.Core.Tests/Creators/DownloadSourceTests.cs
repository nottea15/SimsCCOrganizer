using SimsModManager.Core.Creators;
using SimsModManager.Core.Files;

namespace SimsModManager.Core.Tests.Creators;

public sealed class DownloadSourceTests
{
    [Theory]
    [InlineData("https://www.patreon.com/simstrouble", "Patreon", "simstrouble", "patreon.com/simstrouble")]
    [InlineData("https://www.patreon.com/c/PixelPeach/posts", "Patreon", "PixelPeach", "patreon.com/PixelPeach")]
    [InlineData("https://www.patreon.com/cw/velvetcc", "Patreon", "velvetcc", "patreon.com/velvetcc")]
    [InlineData("https://www.patreon.com/posts/wavy-bob-hair-123456", "Patreon", null, null)]
    [InlineData("https://www.thesimsresource.com/artists/luxeAtelier/downloads/details/category/sims4/title/gown/id/1/", "The Sims Resource", "luxeAtelier", "thesimsresource.com/artists/luxeAtelier")]
    [InlineData("https://www.thesimsresource.com/members/Sentate/", "The Sims Resource", "Sentate", "thesimsresource.com/members/Sentate")]
    [InlineData("https://www.thesimsresource.com/downloads/1650000", "The Sims Resource", null, null)]
    [InlineData("https://greenwillowcc.tumblr.com/post/7000/plants", "Tumblr", "greenwillowcc", "greenwillowcc.tumblr.com")]
    [InlineData("https://www.tumblr.com/greenwillowcc/7000/plants", "Tumblr", "greenwillowcc", "tumblr.com/greenwillowcc")]
    [InlineData("https://www.tumblr.com/tagged/sims4cc", "Tumblr", null, null)]
    [InlineData("https://64.media.tumblr.com/abc/s400x600/pic.png", "Tumblr", null, null)]
    [InlineData("https://www.curseforge.com/members/cozybunny/projects", "CurseForge", "cozybunny", "curseforge.com/members/cozybunny")]
    [InlineData("https://www.curseforge.com/sims4/mods/better-bakery", "CurseForge", null, null)]
    [InlineData("https://moonlit.itch.io/kitchen", "itch.io", "moonlit", "moonlit.itch.io")]
    [InlineData("https://ko-fi.com/velvetcc", "Ko-fi", "velvetcc", "ko-fi.com/velvetcc")]
    [InlineData("https://ko-fi.com/s/abc123", "Ko-fi", null, null)]
    [InlineData("https://simfileshare.net/download/123456/", "SimFileShare", null, null)]
    [InlineData("https://c10.patreonusercontent.com/4/patreon-media/p/post/1/abc", "Patreon", null, null)]
    [InlineData("https://www.mediafire.com/file/x/set.zip/file", "MediaFire", null, null)]
    [InlineData("https://www.example.org/cc/set.zip", "example.org", null, null)]
    public void WebDownloads(string url, string site, string? creator, string? creatorUrl)
    {
        var source = DownloadSource.From(new ZoneInfo(null, url));

        Assert.NotNull(source);
        Assert.Equal(site, source.Site);
        Assert.Equal(creator, source.Creator);
        Assert.Equal(creatorUrl, source.CreatorUrl);
        Assert.Null(source.ArchivePath);
    }

    [Fact]
    public void ThePageNamesTheCreator_TheFileHostTheSite()
    {
        var source = DownloadSource.From(new ZoneInfo(
            "https://c10.patreonusercontent.com/4/patreon-media/p/post/1/file.zip", "https://www.patreon.com/simstrouble"));

        Assert.Equal(("Patreon", "simstrouble"), (source?.Site, source?.Creator));
    }

    [Theory]
    [InlineData(@"C:\Users\me\Downloads\clothes&hair&accessory.zip", "clothes&hair&accessory")]
    [InlineData(@"D:\CC\pixelpeach_set.zip", "pixelpeach_set")]
    [InlineData(@"\\nas\share\cc.rar", "cc")]
    [InlineData("file:///C:/Users/me/Downloads/velvet.zip", "velvet")]
    public void ExtractedFromALocalArchive(string referrer, string archiveName)
    {
        var source = DownloadSource.From(new ZoneInfo(null, referrer));

        Assert.NotNull(source);
        Assert.Null(source.Site);
        Assert.Equal(archiveName, source.ArchiveName);
        Assert.Equal(source.ArchivePath?.ToUpperInvariant(), source.ArchiveKey);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("not a url", null)]
    [InlineData("javascript:alert(1)", "ftp://x/y")]
    public void NothingUseful_IsNull(string? host, string? referrer) =>
        Assert.Null(DownloadSource.From(host is null && referrer is null ? null : new ZoneInfo(host, referrer)));

    [Fact]
    public void ImplausibleNames_InUrls_AreNotCreators() =>
        Assert.Null(DownloadSource.From(new ZoneInfo(null, "https://www.patreon.com/cc"))?.Creator);
}
