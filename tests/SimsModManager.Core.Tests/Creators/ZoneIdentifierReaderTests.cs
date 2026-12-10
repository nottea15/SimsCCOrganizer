using SimsModManager.Core.Files;
using SimsModManager.TestKit;

namespace SimsModManager.Core.Tests.Creators;

public sealed class ZoneIdentifierReaderTests
{
    [Fact]
    public void Parse_ReadsHostAndReferrer()
    {
        var zone = ZoneIdentifierReader.Parse("[ZoneTransfer]\r\nZoneId=3\r\nReferrerUrl=https://www.patreon.com/simstrouble\r\nHostUrl=https://c10.patreonusercontent.com/x.zip\r\n");

        Assert.Equal(new ZoneInfo("https://c10.patreonusercontent.com/x.zip", "https://www.patreon.com/simstrouble"), zone);
    }

    [Theory]
    [InlineData("[ZoneTransfer]\nZoneId=3\n")]
    [InlineData("")]
    [InlineData("[ZoneTransfer]\nZoneId=3\nHostUrl=about:internet\n")]
    [InlineData("garbage \0\0 with no keys")]
    public void Parse_WithoutUrls_IsNull(string text) => Assert.Null(ZoneIdentifierReader.Parse(text));

    [Fact]
    public void Parse_CutsVeryLongValues()
    {
        var zone = ZoneIdentifierReader.Parse("HostUrl=https://x.com/" + new string('a', 10_000));

        Assert.Equal(ZoneIdentifierReader.MaxUrlLength, zone?.HostUrl?.Length);
    }

    [Fact]
    public void TryRead_ReadsTheAlternateStream()
    {
        if (!OperatingSystem.IsWindows())
        {
            return; // streams are an NTFS feature
        }

        using var temp = new TempDirectory();
        var file = temp.Combine("hair.package");
        File.WriteAllText(file, "cc");
        Assert.Null(ZoneIdentifierReader.TryRead(file));

        File.WriteAllText(file + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\nReferrerUrl=C:\\Downloads\\set.zip\r\n");

        Assert.Equal(new ZoneInfo(null, @"C:\Downloads\set.zip"), ZoneIdentifierReader.TryRead(file));
        Assert.Equal("cc", File.ReadAllText(file)); // the file itself is untouched
    }

    [Fact]
    public void TryRead_AMissingFile_IsNull() => Assert.Null(ZoneIdentifierReader.TryRead(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".package")));
}
