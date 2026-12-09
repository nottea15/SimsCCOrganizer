using System.Globalization;
using SimsModManager.App.ViewModels;

namespace SimsModManager.App.Tests;

public sealed class FormattingTests
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(1023, "1023 B")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(1024 * 1024, "1 MB")]
    [InlineData(20_079_000_000, "18.7 GB")]
    public void FileSize(long bytes, string expected) => Assert.Equal(expected, Formatting.FileSize(bytes, Invariant));

    [Theory]
    [InlineData("2026-12-09T18:03:00Z", "today 18:03")]
    [InlineData("2026-12-08T09:15:00Z", "yesterday 09:15")]
    [InlineData("2026-12-01T18:03:00Z", "12/01/2026 18:03")]
    public void When(string scanned, string expected)
    {
        var now = DateTimeOffset.Parse("2026-12-09T20:00:00Z", Invariant);
        var utc = DateTime.Parse(scanned, Invariant, DateTimeStyles.AdjustToUniversal);

        Assert.Equal(expected, Formatting.When(utc, now, TimeZoneInfo.Utc, Invariant));
    }

    [Fact]
    public void When_UsesTheLocalDay_NotTheUtcDay()
    {
        // 23:30 UTC on the 8th is already the 9th in UTC+2.
        var plusTwo = TimeZoneInfo.CreateCustomTimeZone("UTC+2", TimeSpan.FromHours(2), "UTC+2", "UTC+2");
        var now = DateTimeOffset.Parse("2026-12-09T10:00:00Z", Invariant);
        var utc = new DateTime(2026, 12, 8, 23, 30, 0, DateTimeKind.Utc);

        Assert.Equal("today 01:30", Formatting.When(utc, now, plusTwo, Invariant));
    }
}
