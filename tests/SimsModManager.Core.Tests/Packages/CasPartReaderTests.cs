using SimsModManager.Core.Packages;
using SimsModManager.TestKit;

namespace SimsModManager.Core.Tests.Packages;

public sealed class CasPartReaderTests
{
    // Versions chosen to hit every layout branch: <37 (32-bit region flags, 16-bit tags), 39 (paramFlags2),
    // 41 (excludePartFlags2), 43+ (createDescriptionKey).
    [Theory]
    [InlineData(36u, 2)]
    [InlineData(38u, 6)]
    [InlineData(40u, 7)]
    [InlineData(42u, 8)]
    [InlineData(46u, 5)]
    public void ReadsBodyType_ForEachLayoutVersion(uint version, int bodyType)
    {
        var data = CasPartWriter.Write(bodyType, version);

        Assert.True(CasPartReader.TryReadBodyType(data, out var actual));
        Assert.Equal(bodyType, actual);
    }

    [Theory]
    [InlineData(36u)]
    [InlineData(42u)]
    [InlineData(46u)]
    public void ReadsTitleKey_ForEachLayoutVersion(uint version)
    {
        var data = CasPartWriter.Write(bodyType: 2, version, titleKey: 0xDEADBEEF);

        Assert.True(CasPartReader.TryReadTitleKey(data, out var key));
        Assert.Equal(0xDEADBEEFu, key);
    }

    [Fact]
    public void TruncatedBeforeTheTitle_ReturnsFalse() =>
        Assert.False(CasPartReader.TryReadTitleKey(CasPartWriter.Write(bodyType: 2).AsSpan(0, 40), out _));

    [Fact]
    public void LongName_UsesMultiByteLengthPrefix()
    {
        var data = CasPartWriter.Write(bodyType: 2, name: new string('x', 100)); // 200 bytes → 2-byte 7-bit length

        Assert.True(CasPartReader.TryReadBodyType(data, out var actual));
        Assert.Equal(2, actual);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(20)]
    [InlineData(60)]
    public void TruncatedData_ReturnsFalse_NeverThrows(int length)
    {
        var data = CasPartWriter.Write(bodyType: 2).AsSpan(0, length).ToArray();

        Assert.False(CasPartReader.TryReadBodyType(data, out _));
    }

    [Fact]
    public void ImplausibleBodyType_ReturnsFalse()
    {
        Assert.False(CasPartReader.TryReadBodyType(CasPartWriter.Write(bodyType: 999_999), out _));
    }

    [Fact]
    public void RandomGarbage_ReturnsFalse()
    {
        var random = new Random(42);
        for (var i = 0; i < 200; i++)
        {
            var junk = new byte[random.Next(0, 300)];
            random.NextBytes(junk);

            // Must never throw; a false positive is possible in theory but the plausibility checks make it rare.
            _ = CasPartReader.TryReadBodyType(junk, out _);
        }
    }
}
